using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

public class Nb3ToSql {
    public class Part { public string Filename, Checksum; }
    public class Entry { public string Name, Type, Rows; public Part Metadata; }
    public class Manifest { public string Encryption, DatabaseType, MetaVersion; public Entry[] Objects; }
    public class Definition {
        public string Name, Type, DDL, AutoIncrement;
        public string[] Fields;
        public Part[] Data;
        public object[] SubDDL, IndexDDL, TriggerDDL;
    }
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 16777216 };
    static void Require(bool ok, string message) {
        if (!ok) throw new InvalidDataException(message);
    }
    // NB3 30100 uses a flat TAR with the manifest at the end.
    class Archive {
        readonly BinaryReader reader;
        readonly Dictionary<string,long> offsets = new Dictionary<string,long>();
        readonly Dictionary<string,int> sizes = new Dictionary<string,int>();
        public Archive(Stream input) {
            reader = new BinaryReader(input);
            while (input.Position < input.Length) {
                byte[] h = reader.ReadBytes(512);
                Require(h.Length == 512, "TAR 文件头不完整");
                if (h[0] == 0) break;
                string name = Encoding.ASCII.GetString(h,0,100).TrimEnd('\0');
                Require(h[156] == 48 || h[156] == 0, "不支持的 TAR 条目 " + name);
                int size = Convert.ToInt32(Encoding.ASCII.GetString(h,124,12).Trim('\0',' '),8);
                Require(size >= 0 && size <= 268435456 && input.Length-input.Position >= size, "分片过大或不完整 " + name);
                offsets.Add(name,input.Position);
                sizes.Add(name,size);
                input.Position += ((size+511L)/512)*512;
            }
        }
        public byte[] Get(string name) {
            Require(offsets.ContainsKey(name), "归档缺少 " + name);
            reader.BaseStream.Position = offsets[name];
            return reader.ReadBytes(sizes[name]);
        }
        public string Read(Part part) {
            byte[] bytes = Get(part.Filename);
            using (var sha = SHA1.Create()) {
                string digest = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
                Require(String.Equals(part.Checksum,digest,StringComparison.OrdinalIgnoreCase),"校验失败 " + part.Filename);
            }
            using (var gz = new GZipStream(new MemoryStream(bytes),CompressionMode.Decompress))
            using (var buffer = new MemoryStream()) {
                byte[] block = new byte[65536];
                int n;
                while ((n = gz.Read(block,0,block.Length)) > 0) {
                    Require(buffer.Length+n <= 268435456,"单个解压分片超过 256 MiB");
                    buffer.Write(block,0,n);
                }
                return Utf8.GetString(buffer.GetBuffer(),0,(int)buffer.Length);
            }
        }
    }
    public static string Quote(string name) { return "\x60" + name.Replace("\x60","\x60\x60") + "\x60"; }
    public delegate void Progress(int percent, string text);
    public delegate void Statement(string sql, bool routine);
    public static void FileSql(TextWriter writer, string sql, bool routine) {
        if (!routine) { writer.WriteLine(sql+";"); return; }
        string delimiter = "$$";
        while (sql.Contains(delimiter)) delimiter += "$";
        writer.WriteLine("DELIMITER "+delimiter+"\n"+sql+delimiter+"\nDELIMITER ;");
    }
    static long WriteTable(Archive archive, Statement send, Definition table) {
        string prefix = "INSERT INTO "+Quote(table.Name)+" ("+String.Join(",",table.Fields.Select(Quote))+") VALUES\n";
        long count = 0;
        foreach (var part in table.Data ?? new Part[0]) {
            string data = archive.Read(part);
            int size = 0;
            var batch = new List<string>();
            foreach (string row in data.Split(new string[]{"\u001e\n"},StringSplitOptions.None)) {
                Require(row.Length >= 2 && row[0]=='(' && row[row.Length-1]==')',"无法识别记录格式 "+table.Name);
                int bytes = Utf8.GetByteCount(row)+2;
                if (batch.Count>0 && (size+bytes>1000000 || batch.Count>=1000)) {
                    send(prefix+String.Join(",\n",batch),false);
                    size=0;
                    batch.Clear();
                }
                batch.Add(row);
                size += bytes;
                count++;
            }
            if (batch.Count>0) send(prefix+String.Join(",\n",batch),false);
        }
        return count;
    }
    static string Trigger(object raw) {
        var dict = raw as IDictionary<string,object>;
        string sql = raw as string;
        if (dict!=null && dict.ContainsKey("DDL")) sql=dict["DDL"] as string;
        Require(!String.IsNullOrWhiteSpace(sql),"无法识别 TriggerDDL 格式");
        return sql.Trim().TrimEnd(';');
    }
    // File output and live import share the same ordered statements. DELIMITER is client syntax only.
    public static string ConvertBackup(Stream input, Statement send, Progress progress, Action<string,long> verify=null) {
        input.Position=0;
        var archive = new Archive(input);
        var meta = Json.Deserialize<Manifest>(Utf8.GetString(archive.Get("meta.json")));
        Require(meta.Encryption=="None","仅支持未加密的 NB3");
        Require(meta.MetaVersion=="30100" && (meta.DatabaseType=="MARIADB" || meta.DatabaseType=="MYSQL"),"仅支持 MySQL / MariaDB NB3 30100");
        var checks = new Dictionary<string,long>();
        var triggers = new List<string>();
        long total = 0;
        int i = 0;
        send("SET NAMES utf8mb4",false);
        send("SET SESSION sql_mode='STRICT_ALL_TABLES,NO_AUTO_VALUE_ON_ZERO'",false);
        foreach (var item in meta.Objects.OrderBy(x=>x.Type=="Table"?0:1)) {
            progress(i++*90/meta.Objects.Length,item.Name);
            var obj = Json.Deserialize<Definition>(archive.Read(item.Metadata));
            Require(obj.Name==item.Name && obj.Type==item.Type && !String.IsNullOrWhiteSpace(obj.DDL),"对象定义错误 "+item.Name);
            Require(!new []{obj.SubDDL,obj.IndexDDL}.Any(x=>x!=null && x.Length>0),"暂不支持额外 DDL "+obj.Name);
            switch (obj.Type) {
                case "Table":
                    send(obj.DDL.Replace("utf8mb3","utf8").TrimEnd().TrimEnd(';'),false);
                    long count = WriteTable(archive,send,obj);
                    Require(count==Int64.Parse(item.Rows),"记录数不符 "+obj.Name);
                    if (!String.IsNullOrWhiteSpace(obj.AutoIncrement)) {
                        ulong next;
                        Require(UInt64.TryParse(obj.AutoIncrement.Trim(),System.Globalization.NumberStyles.None,
                            System.Globalization.CultureInfo.InvariantCulture,out next),"自增值无效 "+obj.Name);
                        if (next>0) send("ALTER TABLE "+Quote(obj.Name)+" AUTO_INCREMENT = "+next,false);
                    }
                    total += count;
                    checks.Add(obj.Name,count);
                    break;
                case "View": send(obj.DDL.TrimEnd().TrimEnd(';'),false); break;
                case "Function":
                case "Procedure": send(obj.DDL.TrimEnd().TrimEnd(';'),true); break;
                case "Trigger": triggers.Add(Trigger(obj.DDL)); break;
                default: throw new InvalidDataException("不支持的对象 "+obj.Type);
            }
            foreach (var t in obj.TriggerDDL ?? new object[0]) triggers.Add(Trigger(t));
        }
        progress(90,"创建触发器");
        foreach (string ddl in triggers.Distinct()) send(ddl,true);
        i=0;
        foreach (var pair in checks) {
            progress(91+8*i++/checks.Count,"核对行数  "+pair.Key);
            if (verify!=null) verify(Quote(pair.Key),pair.Value);
            else send("SELECT '"+pair.Key.Replace("\\","\\\\").Replace("'","''")+"',COUNT(*),"+pair.Value+" FROM "+Quote(pair.Key)+" HAVING COUNT(*)<>"+pair.Value,false);
        }
        return String.Format("{0} 张表   /   {1:N0} 行   /   {2} 个触发器",checks.Count,total,triggers.Distinct().Count());
    }
    public static string Available(string path) {
        string destination=Path.ChangeExtension(path,".sql");
        for (int n=1; File.Exists(destination); n++)
            destination = Path.ChangeExtension(path,null)+" ("+n+").sql";
        return destination;
    }
    public static string Run(string source, string destination, Progress progress) {
        string path = Path.GetFullPath(source);
        if (destination == null) destination=Available(path);
        destination = Path.GetFullPath(destination);
        Require(!File.Exists(destination),"输出文件已存在 "+destination);
        string temp = destination+"."+Guid.NewGuid().ToString("N")+".part";
        string summary;
        try {
            using (var input = File.OpenRead(path))
            using (var output = new StreamWriter(new FileStream(temp,FileMode.CreateNew,FileAccess.Write),Utf8,65536)) {
                output.NewLine="\n";
                summary=ConvertBackup(input,(s,r)=>FileSql(output,s,r),progress);
            }
            File.Move(temp,destination);
            progress(100,"已保存 "+destination);
            return summary;
        } finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public static void Init() {
        AppDomain.CurrentDomain.AssemblyResolve += (sender,e)=>{
            string file=new System.Reflection.AssemblyName(e.Name).Name+".dll";
            using(var stream=typeof(Nb3ToSql).Assembly.GetManifestResourceStream(file)) {
                if(stream==null) return null;
                using(var bytes=new MemoryStream()) {
                    stream.CopyTo(bytes);
                    return System.Reflection.Assembly.Load(bytes.ToArray());
                }
            }
        };
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool FreeConsole();
    [STAThread]
    static int Main(string[] args) {
        Init();
        if(args.Length==0) {
            FreeConsole();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }
        Progress log=(p,s)=>{if(p==100)Console.WriteLine(s);};
        try {
            if (args.Length==1 && args[0]=="--help") Console.WriteLine("NB3toSQL.exe [input.nb3 [output.sql]]  无参数启动图形界面");
            else if (args.Length==2 && args[1].EndsWith(".sql",StringComparison.OrdinalIgnoreCase)) Console.WriteLine(Run(args[0],args[1],log));
            else foreach (string file in args) Console.WriteLine(Run(file,null,log));
            return 0;
        } catch (Exception e) { Console.Error.WriteLine("转换失败 "+e.Message); return 1; }
    }
}
