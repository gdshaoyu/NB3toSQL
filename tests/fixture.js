// Synthetic NB3 30100 fixture. Run from the project directory with Node.js.
const fs = require('fs'), z = require('zlib'), crypto = require('crypto');
const blocks = [], Objects = [];
function add(name, data) {
  const h = Buffer.alloc(512);
  h.write(name);
  h.write(data.length.toString(8),124);
  h[156] = 48;
  blocks.push(h, data, Buffer.alloc((512-data.length%512)%512));
}
function gzip(Filename, text) {
  const data = z.gzipSync(text);
  add(Filename, data);
  return {Filename, Checksum:crypto.createHash('sha1').update(data).digest('hex')};
}
function object(Type,Name,DDL,attrs={},Rows=0) {
  const body = JSON.stringify({Type,Name,DDL,...attrs});
  Objects.push({Type,Name,Rows:String(Rows),Metadata:gzip(Name+'.meta.json.gz',body)});
}
object('Table','items','CREATE TABLE items(id INT AUTO_INCREMENT PRIMARY KEY, n INT)',{
  AutoIncrement:'87', Fields:['id','n'], Data:[gzip('items.sql.gz','(1, 3)\x1e\n(2, 5)')],
  TriggerDDL:['CREATE TRIGGER bump BEFORE INSERT ON items FOR EACH ROW BEGIN SET @step=1; SET NEW.n=NEW.n+@step; END']
},2);
object('Trigger','adjust','CREATE TRIGGER adjust BEFORE UPDATE ON items FOR EACH ROW SET NEW.n=NEW.n+2');
add('meta.json',Buffer.from(JSON.stringify({Encryption:'None',MetaVersion:'30100',DatabaseType:'MYSQL',Objects})));
fs.writeFileSync('dist/sample.nb3',Buffer.concat([...blocks,Buffer.alloc(1024)]));
