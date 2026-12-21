using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

class Nb3ToSql {
    public class Part { public string Filename, Checksum; }
    public class Entry { public string Name, Type, Rows; public Part Metadata; }
    public class Manifest { public string Encryption, DatabaseType, MetaVersion; public Entry[] Objects; }
    public class Definition {
        public string Name, Type, DDL;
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
    static string Quote(string name) { return "\x60" + name.Replace("\x60","\x60\x60") + "\x60"; }
    static long WriteTable(Archive archive, StreamWriter output, Definition table) {
        string prefix = "INSERT INTO "+Quote(table.Name)+" ("+String.Join(",",table.Fields.Select(Quote))+") VALUES\n";
        long count = 0;
        foreach (var part in table.Data) {
            string data = archive.Read(part);
            int size = 0, batch = 0;
            foreach (string row in data.Split(new string[]{"\u001e\n"},StringSplitOptions.None)) {
                Require(row.Length >= 2 && row[0]=='(' && row[row.Length-1]==')',"无法识别记录格式 " + table.Name);
                int bytes = Utf8.GetByteCount(row)+2;
                if (batch > 0 && (size+bytes > 1000000 || batch >= 1000)) {
                    output.WriteLine(";");
                    size = batch = 0;
                }
                output.Write(batch == 0 ? prefix : ",\n");
                output.Write(row);
                size += bytes;
                batch++;
                count++;
            }
            if (batch > 0) output.WriteLine(";");
        }
        return count;
    }
    static void Export(Stream input, StreamWriter output) {
        output.NewLine = "\n";
        var archive = new Archive(input);
        var meta = Json.Deserialize<Manifest>(Utf8.GetString(archive.Get("meta.json")));
        Require(meta.Encryption=="None","仅支持未加密的 NB3");
        Require(meta.MetaVersion=="30100" && (meta.DatabaseType=="MARIADB" || meta.DatabaseType=="MYSQL"),"仅支持 MySQL / MariaDB NB3 30100");
        var checks = new List<string>();
        long total = 0;
        int i = 0;
        output.WriteLine("SET NAMES utf8mb4;\nSET SESSION sql_mode='STRICT_ALL_TABLES,NO_AUTO_VALUE_ON_ZERO';");
        foreach (var item in meta.Objects.OrderBy(x=>x.Type=="Table"?0:1)) {
            var obj = Json.Deserialize<Definition>(archive.Read(item.Metadata));
            Require(obj.Name==item.Name && obj.Type==item.Type && !String.IsNullOrWhiteSpace(obj.DDL),"对象定义错误 "+item.Name);
            Require(!new []{obj.SubDDL,obj.IndexDDL,obj.TriggerDDL}.Any(x=>x!=null && x.Length>0),"暂不支持额外 DDL "+obj.Name);
            i++;
            if (i%20==0 || i==meta.Objects.Length) Console.WriteLine("[{0}/{1}] {2}",i,meta.Objects.Length,obj.Name);
            switch (obj.Type) {
                case "Table":
                    output.WriteLine(obj.DDL.Replace("utf8mb3","utf8")+";");
                    long count = WriteTable(archive,output,obj);
                    Require(count==Int64.Parse(item.Rows),"记录数不符 "+obj.Name);
                    total += count;
                    checks.Add("SELECT '"+obj.Name.Replace("\\","\\\\").Replace("'","''")+"',COUNT(*),"+count+" FROM "+Quote(obj.Name)+" HAVING COUNT(*)<>"+count+";");
                    break;
                case "View": output.WriteLine(obj.DDL+";"); break;
                case "Function":
                case "Procedure":
                    Require(!obj.DDL.Contains("$$"),"存储过程含有分隔符 $$");
                    output.WriteLine("DELIMITER $$\n"+obj.DDL+"$$\nDELIMITER ;"); break;
                default: throw new InvalidDataException("不支持的对象 "+obj.Type);
            }
        }
        output.WriteLine(String.Join("\n",checks));
        Console.WriteLine("共 {0} 张表，{1:N0} 行，其他对象 {2} 个",checks.Count,total,i-checks.Count);
    }
    static void Run(string source, string destination) {
        string path = Path.GetFullPath(source);
        if (destination == null) {
            destination = Path.ChangeExtension(path,".sql");
            for (int n=1; File.Exists(destination); n++)
                destination = Path.ChangeExtension(path,null)+" ("+n+").sql";
        }
        destination = Path.GetFullPath(destination);
        Require(!File.Exists(destination),"输出文件已存在 "+destination);
        string temp = destination+"."+Guid.NewGuid().ToString("N")+".part";
        Console.WriteLine("正在转换 "+path);
        try {
            using (var input = File.OpenRead(path))
            using (var output = new StreamWriter(new FileStream(temp,FileMode.CreateNew,FileAccess.Write),Utf8,65536))
                Export(input,output);
            File.Move(temp,destination);
            Console.WriteLine("已保存 "+destination);
        } finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    [STAThread]
    static int Main(string[] args) {
        bool interactive = args.Length==0;
        int result = 0;
        try {
            if (interactive) {
                using (var dialog = new OpenFileDialog { Title="选择 NB3 备份，可多选",Filter="Navicat 备份|*.nb3",Multiselect=true }) {
                    if (dialog.ShowDialog()!=DialogResult.OK) return 0;
                    args = dialog.FileNames;
                }
            }
            if (args.Length==1 && args[0]=="--help") Console.WriteLine("NB3toSQL.exe input.nb3 [output.sql]  或拖入多个 NB3");
            else if (args.Length==2 && args[1].EndsWith(".sql",StringComparison.OrdinalIgnoreCase)) Run(args[0],args[1]);
            else foreach (string file in args) Run(file,null);
        } catch (Exception e) { Console.Error.WriteLine("转换失败 "+e.Message); result=1; }
        if (interactive || (result!=0 && !Console.IsInputRedirected)) {
            Console.WriteLine("按回车关闭");
            Console.ReadLine();
        }
        return result;
    }
}
