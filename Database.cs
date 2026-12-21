using System;
using System.IO;
using MySqlConnector;

public sealed class Database {
    public string Host, User, Password, Schema;
    public uint Port;
    public bool Create;
    MySqlConnection Open() {
        if (String.IsNullOrWhiteSpace(Host) || Host.Contains(",") || String.IsNullOrWhiteSpace(User)
            || String.IsNullOrWhiteSpace(Schema) || Port<1 || Port>65535)
            throw new ArgumentException("请填写主机、端口、用户名和目标库名");
        bool local=Host=="127.0.0.1" || Host=="localhost" || Host=="::1";
        var settings=new MySqlConnectionStringBuilder {
            Server=Host, Port=Port, UserID=User, Password=Password, Pooling=false,
            ConnectionTimeout=10, DefaultCommandTimeout=600, AllowLoadLocalInfile=false, AllowUserVariables=true,
            TlsVersion="TLS 1.2", SslMode=local ? MySqlSslMode.Preferred : MySqlSslMode.VerifyFull
        };
        var db=new MySqlConnection(settings.ConnectionString);
        try { db.Open(); return db; } catch { db.Dispose(); throw; }
    }
    public string Test() {
        using(var db=Open()) return "连接成功   /   "+db.ServerVersion;
    }
    static void Execute(MySqlConnection db,string sql) {
        using(var cmd=db.CreateCommand()) { cmd.CommandText=sql; cmd.ExecuteNonQuery(); }
    }
    public string Import(string path,Nb3ToSql.Progress progress) {
        using(var input=File.OpenRead(path)) {
            // Keep the same file locked until the entire import is complete.
            Nb3ToSql.ConvertBackup(input,(s,r)=>{},(p,s)=>progress(p/5,"预检  "+s));
            using(var db=Open()) {
                if(Create) Execute(db,"CREATE DATABASE "+Nb3ToSql.Quote(Schema)+" CHARACTER SET utf8mb4");
                db.ChangeDatabase(Schema);
                using(var cmd=db.CreateCommand()) {
                    cmd.CommandText=@"SELECT EXISTS(SELECT 1 FROM information_schema.tables WHERE table_schema=DATABASE())
                        OR EXISTS(SELECT 1 FROM information_schema.routines WHERE routine_schema=DATABASE())
                        OR EXISTS(SELECT 1 FROM information_schema.events WHERE event_schema=DATABASE())";
                    if(Convert.ToInt32(cmd.ExecuteScalar())!=0)
                        throw new InvalidOperationException("目标库已有对象，请选择空库或新建数据库。");
                }
                string summary=Nb3ToSql.ConvertBackup(input,(sql,r)=>Execute(db,sql),
                    (p,s)=>progress(20+p*4/5,s),(table,expected)=>{
                        using(var cmd=db.CreateCommand()) {
                            cmd.CommandText="SELECT COUNT(*) FROM "+table;
                            if(Convert.ToInt64(cmd.ExecuteScalar())!=expected)
                                throw new InvalidDataException("导入后记录数不符 "+table);
                        }
                    });
                progress(100,"导入并校验完成  "+Schema);
                return summary;
            }
        }
    }
}
