# NB3toSQL

Windows 单文件工具，把未加密的 Navicat MySQL / MariaDB `.nb3` 备份导出为 SQL，或直接导入数据库。

Export an unencrypted NB3 backup to SQL or restore it directly into an empty MySQL database. No Navicat or separate MySQL client required.

[下载 Windows EXE](https://github.com/gdshaoyu/NB3toSQL/releases/latest/download/NB3toSQL.exe) · [版本与校验值](https://github.com/gdshaoyu/NB3toSQL/releases) · [MIT](LICENSE) · [第三方许可](THIRD-PARTY-NOTICES.txt)

## 快速开始

需要 Windows 和 .NET Framework 4.7.2 或更高版本。双击程序，选取备份或把文件拖入窗口。

### 导出 SQL 文件

![导出 SQL](docs/export.png)

支持批量导出。输出目录留空时，SQL 保存在原文件旁。同名文件自动加上 ` (1)`、` (2)` 等编号。请为解压后的 SQL 预留足够空间。

直接拖到 EXE 图标、或在命令行传入文件，仍然执行离线导出。

```powershell
.\NB3toSQL.exe "D:\backup\demo.nb3"
.\NB3toSQL.exe "D:\backup\demo.nb3" "D:\out\demo.sql"
.\NB3toSQL.exe "a.nb3" "b.nb3"
```

显式指定的输出目录必须存在，文件必须不存在。成功返回 0，失败返回 1。批量任务遇错停止，已完成的文件保留。手动导入时在 mysql 客户端选中空库后执行 `source D:/out/demo.sql`。文件末尾逐表查询行数，仅返回不一致的记录。

### 直接导入数据库

![直接导入](docs/import.png)

1. 选择一个备份，填写主机、端口、目标库名和账号。点击「测试连接」验证服务器登录。
2. 选择已有空库，或勾选「新建目标库」。新建需要 CREATE 权限，遇到同名库停止。
3. 核对目标并确认。工具预检全部备份分片，随后通过内置 MySqlConnector 执行语句，最后逐表核对行数。不会生成中间 SQL 文件。

**只导入可信备份，使用限定在目标库的账号。** 备份包含可执行 SQL，检查分片和空库不能限制跨库引用。工具检查当前账号可见的表、视图、例程和事件。请避免并发写入。DDL 无法整体回滚，失败可能留下部分对象。

密码只在本次窗口内使用。回环地址优先使用 TLS，远程主机要求受信任且主机名匹配的 TLS 1.2 证书。请勿在 Issue 上传业务备份、SQL、连接信息或密码。

## 格式与限制

- 适配未加密的 MySQL / MariaDB NB3 30100，平铺 TAR 中包含 JSON 元数据与 gzip 分片。按清单校验 SHA-1 和记录数。每个分片压缩前后均限 256 MiB。
- 面向 MySQL 5.7，建表 DDL 中的 `utf8mb3` 统一替换为 `utf8`。保留源 DEFINER，账号权限、外键依赖、跨库引用和大字段包大小可能需要手动调整。
- 表数据写入后，按元数据中有效的正整数 `AutoIncrement` 恢复自增值。实际下一值受服务器及现有最大 ID 限制。
- 支持视图、存储例程、表内 `TriggerDDL` 数组（字符串或含 DDL 的对象）及独立 `Trigger` 对象。触发器延后创建，避免历史数据重复触发。暂不支持单独的 SubDDL、IndexDDL。
- 已用 MariaDB 备份在 MySQL 5.7 验证。自增值和触发器使用合成样本验证，其他版本及元数据变体未充分测试。

## 编译和测试

使用 Windows、.NET 10 SDK 及 .NET Framework 4.7.2 开发包。运行 `.\build.cmd` 还原锁定依赖并生成 `dist\NB3toSQL.exe`。

如已安装 Node.js，可运行 `node tests/fixture.js` 生成合成备份，然后执行 `.\dist\NB3toSQL.exe dist\sample.nb3` 检查输出。样本包含两条记录、自增值 87、插入和更新触发器。在独立测试库导入后执行以下语句验证。

```sql
SELECT * FROM items ORDER BY id; -- (1,3), (2,5)
INSERT INTO items(n) VALUES(10);
SELECT * FROM items WHERE id=87; -- (87,11)
UPDATE items SET n=20 WHERE id=87;
SELECT * FROM items WHERE id=87; -- (87,22)
```

本项目与 Navicat 官方无关联。
