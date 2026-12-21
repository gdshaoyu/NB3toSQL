# NB3toSQL

把未加密的 Navicat MySQL / MariaDB `.nb3` 备份转换为 UTF-8 `.sql` 文件。Windows 单文件工具，全程离线，无需安装 Navicat 或连接数据库。

Offline Windows converter for unencrypted MySQL / MariaDB NB3 backups (format 30100). Drag a backup onto the executable or run the command below. Output targets MySQL 5.7.

[下载 Windows EXE](https://github.com/gdshaoyu/NB3toSQL/releases/latest/download/NB3toSQL.exe) · [所有版本与校验值](https://github.com/gdshaoyu/NB3toSQL/releases) · [MIT License](LICENSE)

## 快速开始

需要 Windows 和 .NET Framework 4.5 或更高版本。

1. 下载 `NB3toSQL.exe`，双击选择备份，或把一个或多个 `.nb3` 文件拖到程序图标上。
2. 在备份旁找到同名的 `.sql` 文件。遇到重名，程序会依次加上 ` (1)`、` (2)`。请为解压后的 SQL 预留足够空间。
3. 检查生成的 SQL。在 MySQL 客户端选中空库后，执行 `source D:/backup/demo.sql`。文件末尾的查询仅在行数不一致时返回差异记录。

**只导入来源可信的备份。** 工具会保留备份内的 SQL 和例程定义。校验值能帮助发现损坏，无法证明 SQL 安全。请勿在公开 Issue 中上传真实备份、导出的 SQL 或数据库凭据。

## PowerShell

```powershell
.\NB3toSQL.exe "D:\backup\demo.nb3"
.\NB3toSQL.exe "D:\backup\demo.nb3" "D:\out\demo.sql"
.\NB3toSQL.exe "a.nb3" "b.nb3"
```

显式指定的输出目录必须存在，目标文件必须尚未创建。成功返回 0，出错返回 1。批量任务遇错停止，已完成的文件保留。

## 兼容范围

- 支持未加密的 MySQL / MariaDB 30100 格式。已用 MariaDB 备份在 MySQL 5.7 验证，其他版本尚未验证。
- 从平铺 TAR 中读取 `meta.json` 和 gzip 分片，核对 SHA-1 及各表记录数，按字段顺序分批生成 INSERT。单个分片压缩前后各限 256 MiB。
- 处理表、视图与存储例程。独立的触发器、索引等额外 DDL 暂不支持。不会自动创建或删除数据库。
- 为适配 MySQL 5.7，建表语句中的 `utf8mb3` 会统一替换为 `utf8`。请核对默认值、注释、外键顺序、源库限定名及 DEFINER 权限。大字段可能需要调整服务器的 `max_allowed_packet`。

## 从源码编译

在装有 .NET Framework 4.x 编译器的 64 位 Windows 上运行 `.\build.cmd`，即可在当前目录生成 `NB3toSQL.exe`。无需安装第三方库。

本项目为独立开源工具，与 Navicat 官方无关联。
