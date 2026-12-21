using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

public sealed class MainForm : Form {
    readonly Color ink=Color.FromArgb(24,43,66), blue=Color.FromArgb(24,88,191);
    readonly Panel settings=new Panel(), options=new Panel();
    readonly TextBox input=new TextBox(), output=new TextBox(), host=new TextBox(),
        port=new TextBox(), user=new TextBox(), password=new TextBox(), schema=new TextBox();
    readonly CheckBox create=new CheckBox();
    readonly RadioButton export=new RadioButton(), import=new RadioButton();
    readonly Button start=new Button(), test=new Button();
    readonly ProgressBar bar=new ProgressBar();
    readonly Label status=new Label(), detail=new Label();
    string[] files=new string[0];
    bool busy;
    T Place<T>(Control parent,T c,string text,int x,int y,int width,int height) where T:Control {
        parent.Controls.Add(c);
        c.SetBounds(x,y,width,height);
        c.Text=text;
        var b=c as Button;
        if(b!=null) {
            b.FlatStyle=FlatStyle.Flat;
            b.FlatAppearance.BorderColor=Color.FromArgb(189,204,225);
            b.BackColor=Color.White;
            b.ForeColor=blue;
            b.Cursor=Cursors.Hand;
        }
        return c;
    }
    void Field(string caption,TextBox box,string value,int x,int y,int width) {
        Place(options,new Label(),caption,x,y,width,24);
        Place(options,box,value,x,y+26,width,28);
    }
    public MainForm() {
        Font=new Font("Microsoft YaHei UI",10);
        AutoScaleDimensions=new SizeF(96,96);
        AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new Size(690,566);
        FormBorderStyle=FormBorderStyle.FixedSingle;
        MaximizeBox=false;
        StartPosition=FormStartPosition.CenterScreen;
        BackColor=Color.FromArgb(244,247,252);
        ForeColor=ink;
        Text="NB3toSQL   ·   0.2.0";
        Place(this,new Label(),"NB3toSQL",28,18,290,42).Font=new Font(Font.FontFamily,20,FontStyle.Bold);
        Place(this,new Label(),"MySQL   /   MariaDB      ·      v0.2.0",345,28,314,26).TextAlign=ContentAlignment.MiddleRight;
        Place(this,settings,"",28,78,634,348).BackColor=Color.White;
        Place(settings,new Label(),"备份文件    ·    可拖入 .nb3",22,18,480,25);
        Place(settings,input,"",22,48,480,30).ReadOnly=true;
        Place(settings,new Button(),"选择文件",514,45,98,33).Click+=(s,e)=>{
            using(var d=new OpenFileDialog {Filter="Navicat 备份|*.nb3",Multiselect=export.Checked})
                if(d.ShowDialog()==DialogResult.OK) SelectFiles(d.FileNames);
        };
        Place(settings,export,"导出 SQL 文件",22,91,172,30).Checked=true;
        Place(settings,import,"直接导入数据库",210,91,190,30);
        Place(settings,options,"",22,136,590,207);
        Field("主机",host,"127.0.0.1",0,0,226);
        Field("端口",port,"3306",240,0,86);
        Field("目标库名",schema,"",340,0,248);
        Field("用户名",user,"",0,62,226);
        Field("密码",password,"",240,62,348);
        password.UseSystemPasswordChar=true;
        Place(options,create,"新建目标库（同名库已存在时停止）",0,127,400,32);
        Place(options,test,"测试连接",462,126,126,34).Click+=async(s,e)=>await Run(true);
        Place(options,new Label(),"只导入空库。远程连接要求可信 TLS 证书，密码不会保存到磁盘。",0,171,590,30);
        var sql=Place(settings,new Panel(),"",22,136,590,207);
        Place(sql,new Label(),"输出目录    ·    留空时保存在原文件旁",0,0,540,24);
        Place(sql,output,"",0,30,478,29);
        Place(sql,new Button(),"浏览",492,27,96,33).Click+=(s,e)=>{
            using(var d=new FolderBrowserDialog())
                if(d.ShowDialog()==DialogResult.OK) output.Text=d.SelectedPath;
        };
        var note=Place(sql,new Label(),"UTF-8   /   MySQL 5.7\r\n\r\n保留表结构、数据、自增值、视图、存储例程和触发器。\r\n同名文件自动编号，原文件保持不变。",0,79,590,116);
        note.Padding=new Padding(12);
        note.BackColor=BackColor;
        options.Visible=false;
        import.CheckedChanged+=(s,e)=>{
            options.Visible=import.Checked;
            sql.Visible=!import.Checked;
            start.Text=import.Checked?"开始导入":"导出 SQL";
        };
        Place(this,bar,"",28,447,634,8);
        Place(this,status,"准备就绪",28,473,453,26).AutoEllipsis=true;
        Place(this,detail,"选择未加密的 NB3 30100 备份",28,503,450,53).AutoEllipsis=true;
        Place(this,start,"导出 SQL",498,477,164,54);
        start.BackColor=blue;
        start.ForeColor=Color.White;
        start.FlatAppearance.BorderSize=0;
        start.Click+=async(s,e)=>await Run(false);
        AllowDrop=true;
        DragEnter+=(s,e)=>{if(!busy && e.Data.GetDataPresent(DataFormats.FileDrop))e.Effect=DragDropEffects.Copy;};
        DragDrop+=(s,e)=>{if(!busy) SelectFiles((string[])e.Data.GetData(DataFormats.FileDrop));};
        FormClosing+=(s,e)=>{if(busy)e.Cancel=true;};
    }
    void SelectFiles(string[] names) {
        if(names==null || names.Any(n=>!n.EndsWith(".nb3",StringComparison.OrdinalIgnoreCase))) {
            MessageBox.Show(this,"请选择 .nb3 文件"); return;
        }
        files=names;
        input.Text=names.Length==1?names[0]:names.Length+" 个备份文件";
        status.Text="已选择 "+names.Length+" 个文件";
        detail.Text=Path.GetFileName(names[0]);
        bar.Value=0;
    }
    async Task Run(bool testing) {
        if(busy) return;
        bool direct=import.Checked;
        string directory=output.Text.Trim();
        uint number;
        UInt32.TryParse(port.Text.Trim(),out number);
        var db=new Database {Host=host.Text.Trim(),Port=number,Schema=schema.Text.Trim(),
            User=user.Text.Trim(),Password=password.Text,Create=create.Checked};
        if(!testing && (files.Length==0 || (direct && files.Length!=1))) {
            MessageBox.Show(this,direct?"导入时请选择一个备份":"请先选择备份"); return;
        }
        if(direct && !testing && MessageBox.Show(this,
            Path.GetFileName(files[0])+"\n→ "+db.User+" @ "+db.Host+":"+number+" / "+db.Schema+
            (db.Create?"（新建）":"（已有空库）")+"\n\n将执行备份中的 SQL。请只导入可信文件，并使用权限受限的账号。\n失败时可能留下部分对象。确认继续？",
            "确认导入",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
        busy=true;
        settings.Enabled=start.Enabled=false;
        bar.Value=0;
        status.Text=testing?"正在连接…":"正在处理…";
        detail.Text="";
        IProgress<Tuple<int,string>> reporter=new Progress<Tuple<int,string>>(v=>{
            bar.Value=v.Item1;
            status.Text=v.Item2;
        });
        Nb3ToSql.Progress report=(p,s)=>reporter.Report(Tuple.Create(p,s));
        try {
            string result=await Task.Run(()=>{
                if(testing) return db.Test();
                if(direct) return db.Import(files[0],report);
                if(directory!="" && !Directory.Exists(directory)) throw new DirectoryNotFoundException("输出目录不存在");
                string summary="";
                for(int i=0;i<files.Length;i++) {
                    string dest=directory==""?null:Nb3ToSql.Available(Path.Combine(directory,Path.GetFileName(files[i])));
                    summary=Nb3ToSql.Run(files[i],dest,(p,s)=>report((i*100+p)/files.Length,s));
                }
                return files.Length==1?summary:"已导出 "+files.Length+" 个文件";
            });
            if(testing) status.Text="连接测试完成";
            detail.Text=result;
        } catch(Exception ex) {
            status.Text="操作失败";
            detail.Text=ex.Message;
            MessageBox.Show(this,ex.Message,"NB3toSQL",MessageBoxButtons.OK,MessageBoxIcon.Error);
        } finally { busy=false; settings.Enabled=start.Enabled=true; }
    }
}
