# 闪记账号与同步服务

Python 3.11 及以上，使用标准库实现 WSGI 接口，数据写入 SQLite。客户端登录成功后可在多台设备间交换记录和图片。首次通过邮箱验证会自动创建账号。无需把 SMTP 密码或验证码密钥发给客户端。

## 运行

1. 在服务所在机器准备仅服务账号可读写的目录和可发信的 SMTP 账号。将 [配置示例](.env.example) 中的值注入服务进程环境。程序不会自动读取文件。必填变量如下。

   | 变量 | 用途 |
   | --- | --- |
   | `BLINK_DB` | SQLite 文件绝对路径，如 `/var/lib/blink/blink.sqlite3`。首次启动自动建表。 |
   | `BLINK_SECRET` | 用 `python -c "import secrets; print(secrets.token_hex(32))"` 生成，所有进程共用，保留在服务器上。 |
   | `BLINK_SMTP_HOST` | 邮件服务主机名。 |
   | `BLINK_SMTP_USER` | SMTP 登录名。默认也用作发件邮箱，可用 `BLINK_SMTP_FROM` 指定发件邮箱。 |
   | `BLINK_SMTP_PASSWORD` | 邮件服务提供的授权码或 SMTP 密码。 |

   默认 `BLINK_SMTP_MODE=ssl`、端口 465。使用 STARTTLS 时将 `BLINK_SMTP_MODE` 设为 `starttls`，端口设为 587 或服务商指定的 `BLINK_SMTP_PORT`。两种模式均校验证书。

2. 在项目根目录用 `python -B Server/blink.py` 做本机联调，默认监听 `127.0.0.1:8721`，可用 `BLINK_PORT` 指定端口。这个入口会发送真实邮件。仅测试时请用下方独立测试入口。

3. 对外服务时仅部署 `blink.py`。用现有 WSGI 服务加载 `blink:from_env()`，例如已配备 Gunicorn 的主机在 `Server` 目录运行以下命令。

   ```sh
   gunicorn --bind 127.0.0.1:8721 'blink:from_env()'
   ```

   通过同机 HTTPS 反向代理转发 `/v1/`，保留请求路径、`Content-Length`、`Authorization`，配置适合图片和完整快照的请求体大小、超时和访问限制。代理须以连接来源地址**覆盖** `X-Real-IP`，再启用 `BLINK_TRUST_PROXY=1` 区分用户 IP。默认不信任转发头。关闭请求体、令牌和敏感头日志。客户端使用 HTTPS 服务根地址，例如 `https://blink.example.com`。

数据库保存邮箱、昵称、登录设备、记录、文件引用和 PNG 原图，服务端可读取内容。只传文件名、来源设备和标识，不上传关联的本地文件和路径。服务端没有端到端加密。按需配置加密磁盘和备份，使用 SQLite 在线备份或停服后完整备份数据库目录，避免遗漏 WAL 中的数据。服务端只保存最新快照。退出登录撤销本次设备令牌，保留云端数据。

## 客户端接口

使用 UTF-8 JSON，上传 PNG 时请求体为原始字节。写请求提供 `Content-Length`。除两个验证码接口外，所有请求都需要 `Authorization: Bearer <token>`。错误返回 `{"error":"中文提示"}`。登录令牌固定 30 天有效。令牌仅在登录成功时返回，服务端仅保存其 SHA-256 散列。

| 请求 | 请求体及返回值 |
| --- | --- |
| `POST /v1/auth/code` | 提交 `{email}`，成功返回 `{ok:true}`。 |
| `POST /v1/auth/verify` | 提交 `{email,code,device}`。验证码为六位数字字符串，设备名为非空文本。成功返回 `{token,deviceId,account}`。每次登录产生独立设备会话。 |
| `GET /v1/me` | 返回 `{id,email,nickname,avatar}`，下称 `account`。 |
| `PATCH /v1/me` | 提交 `{nickname,avatar}`，返回更新后的 `account`。昵称去首尾空白后 1 到 64 个可打印字符，头像为 `face`、`flight` 或 `acorn`。 |
| `GET /v1/devices` | 返回 `{devices:[{id,name,current,lastSeen}]}`，最近活动时间为 UTC 字符串。 |
| `DELETE /v1/devices/{id}` | 撤销该会话，指定当前设备即退出登录。返回 `{ok:true}`。 |
| `GET /v1/sync?since=-1` | 返回 `{revision,account,items}`。首次查询使用 -1，之后传已有版本号。版本相同则省略 `items`。 |
| `PUT /v1/sync` | 提交 `{revision,items}` 完整快照和写入前的版本号。成功返回 `{revision,account}`，版本号加一。 |
| `PUT /v1/images/{sha256}` | 上传 PNG，校验签名、块校验和及 SHA-256，成功返回 `{ok:true}`。 |
| `GET /v1/images/{sha256}` | 返回本账号 PNG 字节，图片不存在则 404。 |

验证码 10 分钟内有效，成功一次或输错五次后失效，重发替换旧码。同邮箱 60 秒内限发一次、每小时限发十次。同一 IP 每十分钟最多发起 20 次发信和 100 次验证。超出返回 429，发送失败返回 503，无效验证码或会话返回 401。只有邮件中包含生产验证码。

### 同步顺序

读取云端快照，客户端合并后，先上传未被当前快照引用的新图片，再提交快照。版本号从 0 开始。冲突返回 409，需重新获取并合并。缺图返回 422，补传后重试。未提交的图片受 24 小时暂存保护，超时后在该账号下一次成功写入快照时清理。已提交图片失去全部引用后随快照更新清理。

`items` 内每条记录格式如下。时间戳为 UTC，秒后可带一至七位小数。`day`、`time`、`deletedUtc` 可空或省略。标题允许为空。图片标识和文件标识都是 64 位小写十六进制 SHA-256。

```json
{
  "id": "entry-1", "title": "确认明天的安排", "body": "",
  "day": "2026-12-17", "time": "09:30", "createdUtc": "2026-12-16T11:15:30Z",
  "done": false, "important": false, "archived": false, "deletedUtc": null,
  "steps": [{"text": "看日历", "done": false}], "photos": [],
  "files": [{"id": "4a0c4b1b1c4d4f311fb76f421490414faabb3204709629b1d8d0899a4fe61d2b", "name": "安排.pdf", "device": "Windows"}]
}
```

## 本机测试

在项目根目录运行。测试仅使用临时库和模拟发件箱。

```sh
python -B -m unittest discover -s Server/Tests -v
python -B Server/Tests/test_server.py
```

第二条命令供客户端联调，输出随机的 `http://127.0.0.1:端口`，仅监听本机。每次请求发码前，测试时钟前进 61 秒。用测试邮箱发码后，调用 `GET /_test/outbox?email=URL编码的测试邮箱` 一次性读取 `{"code":"六位数字"}`。结束时调用 `POST /_test/stop` 退出并清理测试数据。这两个入口只存在于 `Tests/test_server.py`。请勿使用真实个人数据或向外转发测试端口。
