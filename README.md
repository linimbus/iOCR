# iOCR

iOCR 是一个本地 OCR 服务程序，OCR 引擎从 [iRecord](https://github.com/linimbus/iRecordWindows) 迁移而来（RapidOCR PP-OCRv6 small / PP-OCRv5 mobile ONNX 模型，微软 ONNX Runtime，默认 DirectML GPU 推理并在不可用时回退 CPU）。

程序提供两种可在设置界面独立启动 / 停止的 HTTP 服务：

- **OpenAI 兼容 API（OpenAPI 服务）**：`/v1/chat/completions`、`/v1/models`，可直接作为 iRecord 「设置 → 输出与工具 → OCR 引擎 → 添加…」中的外部 OCR 引擎。
- **MCP 服务**：Model Context Protocol Streamable HTTP（JSON-RPC 2.0），端点 `POST /mcp`，提供 `ocr_image` 工具。

## 功能

- 设置界面（`iOCR.exe`）：
  - 选择内置 OCR 模型档位：`small`（PP-OCRv6，默认，精度更高）或 `mobile`（PP-OCRv5，轻量快速）。
  - 设置模型空闲缓存时间（1–1440 分钟，默认 60 分钟）。
  - **两个服务各有独立的绑定 IP、端口、启动 / 停止按钮**，互不影响。
  - 绑定 IP 列表自动从本机网络接口获取，并固定提供 `127.0.0.1`、`::1`、`0.0.0.0`（以及 `::`）。支持 IPv4 / IPv6。
- 默认地址：
  - OpenAPI：`http://127.0.0.1:5180`
  - MCP：`http://127.0.0.1:5181`
- 设置保存在 `%APPDATA%\iOCR\settings.json`，日志保存在 `%LOCALAPPDATA%\iOCR\logs\`。
- 兼容透明背景铺白、超长图片自动分块、行/词坐标框、DirectML 不可用时自动回退 CPU；可通过环境变量 `IRECORD_OCR_DISABLE_DML=1` 强制 CPU、`IRECORD_OCR_MODEL_DIR` 指定自定义模型目录。

> 服务本身不提供身份认证。绑定 `127.0.0.1` / `::1` 仅本机可访问；绑定 `0.0.0.0` / `::` 或局域网 IP 会暴露给其他设备，请自行通过防火墙或网络隔离保护。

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

输出位于 `publish\win-x64\`：包含 `iOCR.exe`、`Microsoft.ML.OnnxRuntime.dll`、`onnxruntime.dll`、`DirectML.dll` 与扁平 `models\` 目录（`PP-OCRv6_det_small.onnx`、`PP-OCRv6_rec_small.onnx`、`ppocrv6_dict.txt`、`ch_PP-OCRv5_det_mobile.onnx`、`ch_PP-OCRv5_rec_mobile.onnx`、`ppocrv5_dict.txt`、`ch_ppocr_mobile_v2.0_cls_mobile.onnx`）。发布包内这些文件必须与 exe 同目录（`models\` 直接存放模型文件）。x86 使用 `-Runtime win-x86`。

## 设置界面

1. 启动 `iOCR.exe`。
2. 在「OCR 引擎」选择模型档位和空闲缓存时间。
3. 在「OpenAPI 服务」或「MCP 服务」卡片：
   - 从「绑定 IP」下拉框选择地址（如 `127.0.0.1`、`::1`、`0.0.0.0` 或本机网卡 IP）。
   - 设置端口（1–65535，两个服务默认分别为 5180 / 5181，可分别修改为不同端口）。
   - 点击「启动服务」/「停止服务」单独控制；运行期间 IP 与端口会锁定，状态栏显示实际监听地址。
4. 关闭窗口时会提示并停止仍在运行的服务。

## OpenAI 兼容 API

服务地址（默认）`http://127.0.0.1:5180`。

### `GET /health`

```json
{"status":"ok","service":"openapi","name":"iOCR","version":"1.0.0"}
```

### `GET /v1/models`

返回 `rapidocr-small` 与 `rapidocr-mobile`：

```json
{
  "object": "list",
  "data": [
    {"id":"rapidocr-small","object":"model","created":1798639730,"owned_by":"iOCR"},
    {"id":"rapidocr-mobile","object":"model","created":1798639730,"owned_by":"iOCR"}
  ]
}
```

### `POST /v1/chat/completions`

兼容 OpenAI Chat Completions：支持 `messages` 中 `content` 数组里的 `image_url`（data URL / Base64 / HTTP(S) 图片 URL），每次可包含 1–16 张图片；`model` 填 `rapidocr-small` 或 `rapidocr-mobile`（其他名称使用设置中的默认模型）。不支持流式输出，返回普通 JSON。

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
- API Key：留空即可（服务忽略认证头）
- 模型：`rapidocr-small` 或 `rapidocr-mobile`
- 超时：建议 60 秒以上

## MCP 服务

服务地址（默认）`http://127.0.0.1:5181/mcp`，使用 **Streamable HTTP**（`POST /mcp`，`Content-Type: application/json`，JSON-RPC 2.0，单请求或批量数组）；`GET /health` 用于健康检查。服务为无状态实现，`notifications/initialized` 等通知返回 `202`。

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
| `model` | 可选：`small`（默认）或 `mobile` |
| `language` | 可选：语言标签，如 `zh-Hans`、`en-US`、`ja-JP` 或 `auto` |

响应示例（`structuredContent` 包含完整文本、行/词坐标框与阶段耗时）：

```json
{
  "jsonrpc": "2.0",
  "id": 3,
  "result": {
    "content": [
      {"type": "text", "text": "HELLO iOCR 2026"}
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
  OcrEngineService.cs     # OCR 调度与模型解析
  RapidOcr.cs             # RapidOCR 推理管线（从 iRecord 迁移）
  OcrDetailedResult.cs / OcrLanguageService.cs
Services/
  HttpInfrastructure.cs   # TcpListener 实现的轻量 HTTP/1.1 服务器（无需 URL ACL/管理员）
  OpenAiOcrEndpoints.cs   # OpenAI 兼容 API
  McpOcrEndpoints.cs      # MCP Streamable HTTP 服务
  OcrRequestProcessor.cs  # 图片加载（路径 / Base64 / URL）与 OCR 公共处理
  OcrHttpService.cs       # 单个服务的启动 / 停止包装
UI/
  MainWindow.cs / UiTheme.cs
models/ocr/               # ONNX 模型与字典（构建时复制到输出目录 models\ 扁平结构）
```
