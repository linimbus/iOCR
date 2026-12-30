// iOCR - minimal Chinese / English UI strings.
using System.Globalization;

namespace iOCR.App;

public static class Localization
{
    private static readonly Dictionary<string, string> Zh = new()
    {
        ["app_title"] = "iOCR 设置",
        ["subtitle"] = "本地 OCR 服务 · RapidOCR / ONNX Runtime",
        ["section_ocr"] = "OCR 引擎",
        ["ocr_model"] = "模型档位",
        ["ocr_model_small"] = "small（PP-OCRv6，默认）",
        ["ocr_model_mobile"] = "mobile（PP-OCRv5，轻量）",
        ["ocr_model_cache"] = "模型空闲缓存（分钟）",
        ["ocr_model_cache_hint"] = "无请求超过该时间后释放已加载的 OCR 模型；下次请求会自动重新加载。",
        ["section_services"] = "HTTP 服务",
        ["services_hint"] = "两个服务可分别启动和停止；绑定 IP 来自本机地址，支持 127.0.0.1、::1、0.0.0.0。",
        ["openai_title"] = "OpenAI 兼容 API（OpenAPI 服务）",
        ["openai_desc"] = "提供 POST /v1/chat/completions 与 GET /v1/models，可直接填入 iRecord 的「外部 OCR 引擎」配置。",
        ["mcp_title"] = "MCP 服务",
        ["mcp_desc"] = "提供 Model Context Protocol Streamable HTTP（POST /mcp，工具 ocr_image）以及 GET /health。",
        ["bind_ip"] = "绑定 IP",
        ["bind_port"] = "端口",
        ["ipv4_loopback"] = "127.0.0.1（IPv4 本机回环）",
        ["ipv6_loopback"] = "::1（IPv6 本机回环）",
        ["ipv4_any"] = "0.0.0.0（全部 IPv4）",
        ["ipv6_any"] = "::（全部 IPv6）",
        ["service_start"] = "启动服务",
        ["service_stop"] = "停止服务",
        ["service_stopped"] = "已停止",
        ["service_running"] = "运行中：{0}",
        ["service_start_failed"] = "启动失败：{0}",
        ["service_conflict"] = "启动失败：端口可能已被占用，或 IP 地址不可绑定。{0}",
        ["endpoint_openai"] = "接口地址：{0}",
        ["endpoint_mcp"] = "MCP 地址：{0}",
        ["close_confirm"] = "有服务正在运行，退出将停止服务。是否继续？",
        ["already_running"] = "iOCR 已在运行。",
        ["unexpected_error"] = "发生未处理错误：{0}",
        ["settings_saved"] = "配置保存在：{0}",
        ["ocr_model_load_failed"] = "无法加载 OCR 模型：{0}",
        ["ocr_model_missing"] = "缺少 OCR 模型文件：{0}",
        ["ocr_language_unsupported"] = "不支持的语言：{0} ({1})",
        ["ocr_engine_name"] = "RapidOCR（内置）"
    };

    private static readonly Dictionary<string, string> En = new()
    {
        ["app_title"] = "iOCR Settings",
        ["subtitle"] = "Local OCR services · RapidOCR / ONNX Runtime",
        ["section_ocr"] = "OCR Engine",
        ["ocr_model"] = "Model profile",
        ["ocr_model_small"] = "small (PP-OCRv6, default)",
        ["ocr_model_mobile"] = "mobile (PP-OCRv5, lightweight)",
        ["ocr_model_cache"] = "Idle model cache (minutes)",
        ["ocr_model_cache_hint"] = "Unload the OCR model after this idle time; the next request reloads it automatically.",
        ["section_services"] = "HTTP Services",
        ["services_hint"] = "Each service starts and stops independently. Bind addresses come from this machine and include 127.0.0.1, ::1 and 0.0.0.0.",
        ["openai_title"] = "OpenAI-compatible API (OpenAPI service)",
        ["openai_desc"] = "Serves POST /v1/chat/completions and GET /v1/models; use it directly as an iRecord external OCR engine.",
        ["mcp_title"] = "MCP Service",
        ["mcp_desc"] = "Serves Model Context Protocol Streamable HTTP (POST /mcp, tool ocr_image) and GET /health.",
        ["bind_ip"] = "Bind IP",
        ["bind_port"] = "Port",
        ["ipv4_loopback"] = "127.0.0.1 (IPv4 loopback)",
        ["ipv6_loopback"] = "::1 (IPv6 loopback)",
        ["ipv4_any"] = "0.0.0.0 (all IPv4)",
        ["ipv6_any"] = ":: (all IPv6)",
        ["service_start"] = "Start service",
        ["service_stop"] = "Stop service",
        ["service_stopped"] = "Stopped",
        ["service_running"] = "Running: {0}",
        ["service_start_failed"] = "Failed to start: {0}",
        ["service_conflict"] = "Failed to start: the port may already be in use or the IP cannot be bound. {0}",
        ["endpoint_openai"] = "Endpoint: {0}",
        ["endpoint_mcp"] = "MCP endpoint: {0}",
        ["close_confirm"] = "Services are running. Exiting will stop them. Continue?",
        ["already_running"] = "iOCR is already running.",
        ["unexpected_error"] = "Unexpected error: {0}",
        ["settings_saved"] = "Settings file: {0}",
        ["ocr_model_load_failed"] = "Failed to load OCR model: {0}",
        ["ocr_model_missing"] = "Missing OCR model file: {0}",
        ["ocr_language_unsupported"] = "Unsupported OCR language: {0} ({1})",
        ["ocr_engine_name"] = "RapidOCR (built-in)"
    };

    private static Dictionary<string, string> Active { get; } =
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("zh", StringComparison.OrdinalIgnoreCase)
            ? Zh
            : En;

    public static string T(string key) => Active.TryGetValue(key, out string? value) ? value : key;

    public static string Format(string key, params object[] args) => string.Format(T(key), args);
}
