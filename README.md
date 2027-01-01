# iOCR

iOCR 是一个本地 OCR 服务程序，OCR 引擎从 [iRecord](https://github.com/linimbus/iRecordWindows) 迁移而来（RapidOCR ONNX 模型，微软 ONNX Runtime，默认 DirectML GPU 推理并在不可用时回退 CPU）。提供四个模型档位：`mobile`（PP-OCRv5 mobile，程序包内置、默认）、`small`（PP-OCRv6 small）、`medium`（PP-OCRv6 medium，高精度）和 `server`（PP-OCRv5 server，高精度）；`small`、`medium` 与 `server` 通过独立模型包按需下载。

程序提供两种可在设置界面独立启动 / 停止的 HTTP 服务：

- **OpenAI 兼容 API（OpenAPI 服务）**：`/v1/chat/completions`、`/v1/models`，可直接作为 iRecord 「设置 → 输出与工具 → OCR 引擎 → 添加…」中的外部 OCR 引擎。
- **MCP 服务**：Model Context Protocol Streamable HTTP（JSON-RPC 2.0），端点 `POST /mcp`，提供 `ocr_image` 工具。

## 功能

- 设置界面（`iOCR.exe`）：
  - 程序不占用任务栏；关闭设置窗口后隐藏到系统托盘并保留一个托盘图标，两个 HTTP 服务继续运行。
  - 托盘图标右下角在任一服务运行时显示绿色圆点；两个服务都停止后圆点消失。左键单击托盘图标可重新打开设置，右键菜单提供「设置」「关于」「退出」。
  - 选择 OCR 模型档位：`mobile`（PP-OCRv5 mobile，内置默认）、`small`（PP-OCRv6 small）、`medium`（PP-OCRv6 medium，高精度）或 `server`（PP-OCRv5 server，高精度）；界面显示各档位是否已安装，未下载的档位可点击对应下载按钮单独下载，展示下载进度并支持取消。
  - 支持配置下载代理地址（如 `http://127.0.0.1:7890`，也支持 `http://user:pass@host:port`）；留空时使用环境变量 `http_proxy`。代理同时作用于模型包下载与程序自动更新。
  - 设置模型空闲缓存时间（1–1440 分钟，默认 60 分钟）。
  - **两个服务各有独立的绑定 IP、端口、API Key、启动 / 停止按钮**，互不影响。
  - 两个服务的所有请求（包括 `/health`，CORS 预检 `OPTIONS` 除外）都必须携带 API Key；界面中可查看、编辑当前密钥，或点击「随机生成」生成新密钥（格式 `sk-iocr-` + 32 位随机字符，192 位熵）。
  - 每个服务卡片提供「一键复制配置」按钮：复制包含服务地址、API Key 与模型 / 认证头的完整 JSON 配置；直接点击界面中的「接口地址」或「MCP 地址」文本可单独复制服务地址，复制结果会在状态栏提示。
  - 绑定 IP 列表自动从本机网络接口获取，并固定提供 `127.0.0.1`、`::1`、`0.0.0.0`（以及 `::`）。支持 IPv4 / IPv6。
  - 界面底部提供「保存设置」按钮：修改先暂存在界面，只有点击「保存设置」才写入 `%APPDATA%\iOCR\settings.json` 并应用；未保存的修改不会记录到配置文件，关闭窗口或退出后会丢失。
  - 新增「启动与更新」区域：`随系统启动`（写入当前用户 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`）、`自动启动服务`（默认开启，程序启动后按已保存配置自动启动 OpenAI 兼容 API 与 MCP 服务）、`自动更新`（默认开启，启动后 3 秒检查一次，之后每 24 小时检查）以及「检查更新」按钮。
  - 自动更新通过 GitHub 官方发布 API 检查新版本，下载 `iOCR-v<版本>-win-<x64|x86>.zip` 官方包，校验大小与 SHA256（发布资源提供 digest 时）后解压到临时目录，经用户确认后由隐藏更新脚本在当前进程退出后替换程序文件并自动重启。
  - 「关于」对话框显示官方网站 `https://github.com/linimbus/iOCR`，并提供「一键打开官方网站」按钮。
- 默认地址：
  - OpenAPI：`http://127.0.0.1:5180`
  - MCP：`http://127.0.0.1:5181`
- 设置保存在 `%APPDATA%\iOCR\settings.json`（包含 `StartWithSystem`、`AutoStartServices`、`AutoUpdate`、`DownloadProxy`、`OcrModelSize`、`OpenAi.ApiKey` 与 `Mcp.ApiKey`；旧版配置文件缺少密钥时，首次加载会自动生成并写回），日志保存在 `%LOCALAPPDATA%\iOCR\logs\`。
- 下载的模型文件安装到程序目录下的 `models\`（或通过环境变量 `IRECORD_OCR_MODEL_DIR` 指定的目录），程序自动更新不会删除已下载的模型包。若所选档位尚未下载，OCR 请求会自动回退到内置的 `mobile` 档位。
- 兼容透明背景铺白、超长图片自动分块、行/词坐标框、VLM 约定 JSON（0–1000 归一化 `[left, top, right, bottom]` 坐标，OpenAI 兼容与 MCP 接口均支持）、DirectML 不可用时自动回退 CPU；可通过环境变量 `IRECORD_OCR_DISABLE_DML=1` 强制 CPU、`IRECORD_OCR_MODEL_DIR` 指定自定义模型目录。

> 服务使用 API Key 认证（详见下文）。绑定 `127.0.0.1` / `::1` 仅本机可访问；绑定 `0.0.0.0` / `::` 或局域网 IP 会暴露给其他设备，请妥善保管 API Key，并自行通过防火墙或网络隔离保护。

## 构建与运行

要求 .NET 10 SDK / Desktop Runtime（Windows 10 2004+，x86 / x64）。

```powershell
dotnet build .\iOCR.csproj -c Release -p:Platform=x64
.\bin\x64\Release\net10.0-windows\iOCR.exe
```

发布单文件可执行程序（ONNX Runtime / DirectML DLL 与 `models\` 外置）：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Runtime win-x64
```

默认 `-ModelProfile mobile`，输出位于 `publish\win-x64\`：包含 `iOCR.exe`、`Microsoft.ML.OnnxRuntime.dll`、`onnxruntime.dll`、`DirectML.dll` 与扁平 `models\` 目录，仅含 `mobile` 档模型（`ch_PP-OCRv5_det_mobile.onnx`、`ch_PP-OCRv5_rec_mobile.onnx`、`ppocrv5_dict.txt`、`ch_ppocr_mobile_v2.0_cls_mobile.onnx`）。这些文件必须与 exe 同目录（`models\` 直接存放模型文件）。x86 使用 `-Runtime win-x86`；`-ModelProfile small` 可临时打包 small 档，`-ModelProfile none` 可发布不带模型的程序。

发布带版本号的 zip 压缩包（版本号读取自 `iOCR.csproj`，输出到 `publish\`）：

```powershell
powershell -ExecutionPolicy Bypass -File .\release.ps1 -Runtime win-x64
```

当前 `1.1.0` 版本会生成：

- `publish\iOCR-v1.1.0-win-x64.zip`：程序包，仅内置 `mobile` 档模型（x86 为 `win-x86`）。
- `publish\iOCR-models-small.zip`：`small` 档独立模型包（PP-OCRv6 small + 字典 + 分类器）。
- `publish\iOCR-models-medium.zip`：`medium` 档独立模型包（PP-OCRv6 medium + 字典 + 分类器）。
- `publish\iOCR-models-server.zip`：`server` 档独立模型包（PP-OCRv5 server + 字典 + 分类器）。

脚本会先调用 `build.ps1` 重新发布并校验程序包只含 mobile 模型，再调用 `model-packages.ps1` 生成三个独立模型包（medium 与 server 档的 ONNX 文件从 ModelScope 官方地址下载并按 SHA256 校验，缓存在 `%TEMP%\iOCR\model-packages\source-cache`；国内网络可传 `-Proxy http://127.0.0.1:7890` 给 `model-packages.ps1`），最后输出各压缩包大小与 SHA256。发布到 GitHub Releases 时，把四个 zip 附加到同一个（最新的）Release 即可，设置界面即可按档位下载。

## 设置界面

1. 启动 `iOCR.exe`。
2. 在「OCR 引擎」选择模型档位和空闲缓存时间；`small` / `medium` / `server` 显示「未下载」时，点击对应的「下载 small」「下载 medium」或「下载 server」获取独立模型包，界面显示下载进度并支持取消；如需代理，先在「下载代理」填入代理地址并点击「保存设置」。
3. 在「启动与更新」区域：
   - 开启或关闭「随系统启动」「自动启动服务」（默认开启）与「自动更新」；点击「检查更新」可立即从 GitHub 官方发布页检查新版本。
   - 随系统启动通过当前用户注册表启动项实现，无需管理员权限；如保存时写入注册表失败，底部会显示错误并保留其他已保存设置。
   - 自动启动服务开启时，每次程序启动（包括随系统启动）都会使用已保存的 IP、端口和 API Key 自动启动两个 HTTP 服务；若端口被占用，对应服务卡片会显示启动失败原因，另一个服务不受影响。
4. 在「OpenAPI 服务」或「MCP 服务」卡片：
   - 从「绑定 IP」下拉框选择地址（如 `127.0.0.1`、`::1`、`0.0.0.0` 或本机网卡 IP）。
   - 设置端口（1–65535，两个服务默认分别为 5180 / 5181，可分别修改为不同端口）。
   - 在「API Key」中查看或修改该服务的认证密钥，或点击「随机生成」生成新密钥；密钥为空时无法启动服务。
   - 点击「一键复制配置」可把完整客户端配置（JSON）复制到剪贴板；直接点击下方的「接口地址」/「MCP 地址」文本可只复制地址。复制成功后状态栏会显示约 1.8 秒的提示。
   - 点击「启动服务」/「停止服务」单独控制；运行期间 IP、端口与 API Key 会锁定（密钥仍可选中复制），状态栏显示实际监听地址。
5. 点击底部「保存设置」写入 `%APPDATA%\iOCR\settings.json` 并应用模型、缓存、开机启动与自动更新设置；窗口底栏会显示约 2.5 秒的保存结果提示。未点击保存时，所有修改只保留在当前会话，不会记录到配置文件。
6. 关闭设置窗口只会隐藏到系统托盘，服务继续运行（不会自动保存未保存的修改）；要彻底退出，请右键点击托盘图标并选择「退出」（如有服务正在运行会先确认，然后停止服务并退出）。

## 系统托盘

- 设置窗口不在任务栏显示；关闭后隐藏在托盘，只保留一个图标；托盘右键菜单采用 WPF-UI Fluent 风格（圆角、阴影、弹出动画与 Fluent 图标），与主窗口视觉一致。
- 任一服务（OpenAI 兼容 API 或 MCP）正在运行时，托盘图标右下角显示绿色小圆点；两个服务都关闭后恢复普通图标。
- 左键单击托盘图标打开设置窗口；右键菜单包含「设置」「关于」「退出」。
- 「关于」对话框显示图标、版本（`1.1.0`）、功能说明、官方网站 `https://github.com/linimbus/iOCR` 以及「一键打开官方网站」按钮（点击网址文本同样可打开）；「退出」会停止所有服务并释放托盘图标。

## 启动与自动更新

- **自动启动服务**：默认开启。每次程序启动并显示设置窗口后，自动使用已保存配置启动 OpenAI 兼容 API 与 MCP 服务（未保存的临时修改不会影响自动启动，因为启动时只读取已保存配置）。关闭该选项并保存后，下次启动程序时两个服务保持停止状态，需手动点击「启动服务」。
- **随系统启动**：开启并保存后，在当前用户注册表 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 写入 `iOCR` = `"<当前 iOCR.exe 完整路径>"`；关闭并保存后删除该值。程序每次启动也会按已保存的开关同步该项。
- **自动更新**：默认开启。程序启动后约 3 秒检查一次 `https://api.github.com/repos/linimbus/iOCR/releases/latest`，之后每 24 小时检查一次；关闭自动更新并保存后停止后台检查。
- **检查更新**：「检查更新」按钮可手动触发同一流程：比较最新 release 版本与当前程序版本（`1.1.0`）→ 在发布资源中选择 `iOCR-v<版本>-win-x64.zip`（x86 系统为 `win-x86`）→ 询问用户 → 下载并校验大小与 SHA256（GitHub 资源提供 `digest` 时）→ 解压校验 `iOCR.exe` 与 `models\` → 用户确认后启动隐藏的 PowerShell 更新脚本并退出当前进程，脚本等待进程结束后把解压文件复制到安装目录并自动启动新版。
- 官方发布包由 `release.ps1` 生成，资产名需为 `iOCR-v<版本>-win-x64.zip`（或 `win-x86`），并附加到 GitHub Releases；当前仓库地址：<https://github.com/linimbus/iOCR>。若仓库尚无 Release，检查更新会提示失败/未找到更新包。
- 更新包下载到系统临时目录 `%TEMP%\iOCR\updates\v<版本>\`；更新失败时会在同目录写入 `apply-update.log` 便于排查。

## OpenAI 兼容 API

服务地址（默认）`http://127.0.0.1:5180`。

所有接口（包括 `GET /health`）都需要在请求头中携带设置界面 OpenAI 卡片的 API Key，以下两种方式任选其一：

- `Authorization: Bearer <API Key>`（OpenAI 客户端标准方式）
- `X-API-Key: <API Key>`（兼容不支持自定义 Authorization 头的客户端）

缺少或错误的 Key 会返回 `401 Unauthorized`，响应头包含 `WWW-Authenticate: Bearer realm="iOCR"`；CORS 预检 `OPTIONS` 请求不要求认证。

```http
GET /health HTTP/1.1
Host: 127.0.0.1:5180
Authorization: Bearer sk-iocr-xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx
```

点击设置界面的「一键复制配置」会生成如下 JSON（地址与密钥取自当前界面配置）：

```json
{
  "name": "iOCR",
  "baseUrl": "http://127.0.0.1:5180/v1",
  "chatCompletionsUrl": "http://127.0.0.1:5180/v1/chat/completions",
  "apiKey": "sk-iocr-xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx",
  "model": "rapidocr-mobile",
  "models": [
    "rapidocr-mobile",
    "rapidocr-small",
    "rapidocr-medium",
    "rapidocr-server"
  ]
}
```

### `GET /health`

```json
{"status":"ok","service":"openapi","name":"iOCR","version":"1.1.0"}
```

### `GET /v1/models`

返回 `rapidocr-mobile`、`rapidocr-small`、`rapidocr-medium` 与 `rapidocr-server`：

```json
{
  "object": "list",
  "data": [
    {"id":"rapidocr-mobile","object":"model","created":1798639730,"owned_by":"iOCR"},
    {"id":"rapidocr-small","object":"model","created":1798639730,"owned_by":"iOCR"},
    {"id":"rapidocr-medium","object":"model","created":1798639730,"owned_by":"iOCR"},
    {"id":"rapidocr-server","object":"model","created":1798639730,"owned_by":"iOCR"}
  ]
}
```

### `POST /v1/chat/completions`

兼容 OpenAI Chat Completions：支持 `messages` 中 `content` 数组里的 `image_url`（data URL / Base64 / HTTP(S) 图片 URL），每次可包含 1–16 张图片；`model` 填 `rapidocr-mobile`、`rapidocr-small`、`rapidocr-medium` 或 `rapidocr-server`（其他名称使用设置中的默认模型；如果请求的档位尚未下载，会自动回退到内置的 `mobile` 档）。不支持流式输出，返回普通 JSON。

**VLM 约定 JSON 输出**：当请求 prompt 中出现 `json` / `box` / `bbox` / `coordinate` / `坐标` / `归一化` / `vlm` 等格式要求，或 `response_format.type` 为 `json_object` / `json_schema` 时，`choices[0].message.content` 只返回如下 JSON（多张图片的行会合并到同一个 `lines` 数组中）：

```json
{"lines":[{"text":"Hello","box":[100,200,300,250]},{"text":"World","box":[100,400,500,460]}]}
```

其中 `box` 为 `[left, top, right, bottom]` 四个 **0–1000 归一化整数**，相对原图宽高、左上角为原点（例如 `[100,200,300,250]` 表示左侧 10%、顶部 20% 到 30% 宽、25% 高）。未要求 JSON 时保持返回纯文本，兼容旧客户端。

示例（iRecord 外部 OCR 引擎发出的请求格式）：

```json
{
  "model": "rapidocr-small",
  "messages": [
    {"role": "system", "content": "You are an OCR engine. Read text from images and return only the text."},
    {
      "role": "user",
      "content": [
        {"type": "text", "text": "Extract all visible text from this image."},
        {"type": "image_url", "image_url": {"url": "data:image/png;base64,iVBORw0KGgo..."}}
      ]
    }
  ],
  "temperature": 0,
  "stream": false
}
```

响应：

```json
{
  "id": "chatcmpl-...",
  "object": "chat.completion",
  "created": 1798639730,
  "model": "rapidocr-small",
  "choices": [
    {
      "index": 0,
      "message": {"role": "assistant", "content": "识别出的文本"},
      "finish_reason": "stop"
    }
  ],
  "usage": {"prompt_tokens": 0, "completion_tokens": 6, "total_tokens": 6}
}
```

在 iRecord 中配置外部 OCR 引擎：

- 名称：任意，例如 `iOCR`
- API 地址：`http://127.0.0.1:5180/v1/chat/completions`（若绑定 `::1` 则为 `http://[::1]:5180/v1/chat/completions`；其他机器用对应 IP）
- API Key：填写设置界面「OpenAI 兼容 API」卡片中的 API Key（请求时放在 `Authorization: Bearer <API Key>` 头中；也可点击设置界面的「随机生成」重新生成，随后同步更新此处）
- 模型：`rapidocr-mobile`（内置）、`rapidocr-small`、`rapidocr-medium` 或 `rapidocr-server`（后三者需先在设置界面下载）
- 超时：建议 60 秒以上

## MCP 服务

服务地址（默认）`http://127.0.0.1:5181/mcp`，使用 **Streamable HTTP**（`POST /mcp`，`Content-Type: application/json`，JSON-RPC 2.0，单请求或批量数组）；`GET /health` 用于健康检查。服务为无状态实现，`notifications/initialized` 等通知返回 `202`。

所有请求（包括 `GET /health`，CORS 预检 `OPTIONS` 除外）都需要在请求头中携带设置界面 MCP 卡片中的 API Key，可使用 `Authorization: Bearer <API Key>` 或 `X-API-Key: <API Key>`。缺少或错误的 Key 会返回 `401 Unauthorized`（带 `WWW-Authenticate: Bearer` 响应头，JSON 错误类型为 `authentication_error`）。

```http
POST /mcp HTTP/1.1
Host: 127.0.0.1:5181
Authorization: Bearer sk-iocr-xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx
Content-Type: application/json
```

MCP 客户端配置示例（自定义请求头；与设置界面「一键复制配置」生成的内容一致，仅地址与密钥不同）：

```json
{
  "mcpServers": {
    "iOCR": {
      "type": "http",
      "url": "http://127.0.0.1:5181/mcp",
      "headers": {
        "Authorization": "Bearer sk-iocr-xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx"
      }
    }
  }
}
```

支持的方法：

- `initialize`：返回 `protocolVersion`、`capabilities.tools`、`serverInfo`。
- `notifications/initialized`：通知，无响应。
- `ping`：返回空对象。
- `tools/list`：返回 `ocr_image` 工具定义。
- `tools/call`：调用 `ocr_image`。

### 工具 `ocr_image`

参数（至少提供一个图片来源）：

| 参数 | 说明 |
| --- | --- |
| `image` | Base64 图片数据或 `data:image/...;base64,...`；也兼容本地路径字符串 |
| `image_path` | iOCR 所在机器上的本地图片路径 |
| `image_url` | HTTP(S) 图片 URL 或 data URL |
| `model` | 可选：`mobile`（默认，跟随设置界面的档位）、`small`、`medium` 或 `server`；未下载的档位会自动回退到 `mobile` |
| `language` | 可选：语言标签，如 `zh-Hans`、`en-US`、`ja-JP` 或 `auto` |
| `format` | 可选：`vlm-json`（默认）或 `text`。`vlm-json` 时 `content[0].text` 只返回下述 VLM 约定 JSON；`text` 时返回纯文本 |

**VLM 约定 JSON 输出**（`content[0].text` 默认格式）：

```json
{"lines":[{"text":"Hello","box":[100,200,300,250]},{"text":"World","box":[100,400,500,460]}]}
```

`box` 为 `[left, top, right, bottom]`，0–1000 归一化整数，相对原图宽高、左上角为原点。`structuredContent.vlm` 同时提供同一份归一化 `lines` 结构，原有 `lines` 字段仍保留像素级坐标框。

响应示例（`structuredContent` 包含完整文本、行/词像素坐标框、VLM 归一化坐标与阶段耗时）：

```json
{
  "jsonrpc": "2.0",
  "id": 3,
  "result": {
    "content": [
      {"type": "text", "text": "{\"lines\":[{\"text\":\"HELLO iOCR 2026\",\"box\":[42,300,754,656]}]}"}
    ],
    "structuredContent": {
      "engineId": "builtin-rapidocr",
      "engineName": "RapidOCR (PP-OCRv6 small)",
      "language": "multilingual",
      "width": 720,
      "height": 180,
      "text": "HELLO iOCR 2026",
      "lines": [
        {
          "text": "HELLO iOCR 2026",
          "boundingBox": {"x": 30, "y": 54, "width": 513, "height": 64},
          "words": []
        }
      ],
      "vlm": {
        "lines": [
          {"text": "HELLO iOCR 2026", "box": [42, 300, 754, 656]}
        ]
      },
      "timings": {"totalMs": 1200.0, "tiles": 1}
    },
    "isError": false
  }
}
```

调用示例：

```json
{
  "jsonrpc": "2.0",
  "id": 3,
  "method": "tools/call",
  "params": {
    "name": "ocr_image",
    "arguments": {"image_path": "C:\\temp\\shot.png", "model": "small"}
  }
}
```

工具执行失败时返回 `result.isError: true` 和错误文本；未知方法 / 未知工具返回标准 JSON-RPC 错误（`-32601` / `-32602`）。

## 目录结构

```text
App/
  AppLog.cs / AppSettings.cs / SettingsStore.cs / Localization.cs / AppFonts.cs
  BindAddressService.cs   # 系统 IP 枚举与地址格式化
  ModelCatalog.cs         # 模型档位目录、文件清单与安装位置
  ModelDownloadService.cs # small/medium/server 独立模型包下载、校验与解压安装
  ProxyHttpClientFactory.cs # 代理感知的 HttpClient 构造
  OcrEngineService.cs     # OCR 调度与模型解析
  RapidOcr.cs             # RapidOCR 推理管线（从 iRecord 迁移）
  UpdateService.cs        # GitHub 官方程序包更新
  OcrDetailedResult.cs / OcrLanguageService.cs
Services/
  HttpInfrastructure.cs   # TcpListener 实现的轻量 HTTP/1.1 服务器（无需 URL ACL/管理员）
  OpenAiOcrEndpoints.cs   # OpenAI 兼容 API
  McpOcrEndpoints.cs      # MCP Streamable HTTP 服务
  OcrRequestProcessor.cs  # 图片加载（路径 / Base64 / URL）与 OCR 公共处理
  OcrHttpService.cs       # 单个服务的启动 / 停止包装
UI/
  MainWindow.cs / UiTheme.cs / TrayIconController.cs / AboutWindow.cs
models/ocr/               # 仓库内置模型与字典（默认仅复制 mobile 档到输出 models\）
build.ps1                 # 发布程序（默认 -ModelProfile mobile）
model-packages.ps1        # 生成 small/medium/server 独立模型 zip 发布包
release.ps1               # 生成程序 zip 与三个模型 zip
```
