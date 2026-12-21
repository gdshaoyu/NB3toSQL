using System;
using System.Drawing;
using System.Windows.Forms;
class Smoke {
    [STAThread]
    static int Main(string[] args) {
        Nb3ToSql.Init();
        try {
            if(args.Length==0) {
                Application.EnableVisualStyles();
                using(var form=new MainForm())
                using(var bitmap=new Bitmap(form.Width,form.Height)) {
                    form.Opacity=0;
                    form.Show();
                    form.DrawToBitmap(bitmap,new Rectangle(0,0,form.Width,form.Height));
                    bitmap.Save("dist/gui.png");
                    foreach(Control panel in form.Controls)
                        foreach(Control c in panel.Controls)
                            if(c is RadioButton && c.Text.StartsWith("直接")) ((RadioButton)c).Checked=true;
                    form.DrawToBitmap(bitmap,new Rectangle(0,0,form.Width,form.Height));
                    bitmap.Save("dist/import.png");
                }
                return 0;
            }
            var db=new Database {Host="127.0.0.1",Port=3306,User=Environment.GetEnvironmentVariable("MYSQL_USER"),
                Password=Environment.GetEnvironmentVariable("MYSQL_PWD"),Schema=args[0],Create=args.Length==1};
            Console.WriteLine(db.Test());
            Console.WriteLine(db.Import(Environment.GetEnvironmentVariable("NB3_SAMPLE") ?? "dist/sample.nb3",delegate{}));
            return 0;
        } catch(Exception e) { Console.WriteLine(e); return 1; }
    }
}
