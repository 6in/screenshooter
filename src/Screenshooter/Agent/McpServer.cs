using System.Text;
using System.Text.Json.Nodes;

namespace Screenshooter.Agent;

/// <summary>
/// 標準入出力で話す MCP サーバー。道具（tools）だけを持つ。
/// 2026-07-28 版（初期化なし、要求ごとに _meta で版を示す）と、それより前の版（initialize で始める）の両方に答える。
/// </summary>
public sealed class McpServer(Func<string, JsonObject, Task<JsonObject>> call)
{
    private const string Modern = "2026-07-28", Meta = "io.modelcontextprotocol/";
    private static readonly string[] Legacy = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];

    private bool _initialized;

    public async Task RunAsync(Stream input, Stream output)
    {
        using var reader = new StreamReader(input, new UTF8Encoding(false));
        while (await reader.ReadLineAsync() is { } line)
        {
            if (line.Length == 0) continue;
            if (await HandleAsync(line) is not { } reply) continue;
            await output.WriteAsync(Encoding.UTF8.GetBytes(reply.ToJsonString() + "\n"));
            await output.FlushAsync();
        }
    }

    /// <summary>返事の要らない通知なら null。</summary>
    internal async Task<JsonObject?> HandleAsync(string line)
    {
        JsonObject? message;
        string? method;
        try
        {
            message = JsonNode.Parse(line) as JsonObject;
            method = Text(message?["method"]);
        }
        catch (Exception) { return Error(null, -32700, "Parse error"); }
        if (message == null || (method == null && message.ContainsKey("id"))) return Error(message?["id"], -32600, "Invalid Request");
        if (method == null || !message.ContainsKey("id")) return null;

        var id = message["id"];
        try
        {
            var p = message["params"] as JsonObject ?? new JsonObject();
            if (method == "initialize")
            {
                _initialized = true;
                var asked = Text(p["protocolVersion"]);
                return Result(id, new JsonObject
                {
                    ["protocolVersion"] = asked != null && Legacy.Contains(asked) ? asked : Legacy[0],
                    ["capabilities"] = Capabilities(), ["serverInfo"] = Info(), ["instructions"] = AgentToolList.Instructions,
                });
            }

            var meta = p["_meta"] as JsonObject;
            var version = Text(meta?[Meta + "protocolVersion"]);
            bool modern = version != null;
            if (!modern && !_initialized && method != "ping") return Error(id, -32602, $"Missing _meta[\"{Meta}protocolVersion\"]");
            if (modern && version != Modern)
                return Error(id, -32022, "Unsupported protocol version", new JsonObject { ["supported"] = Versions(), ["requested"] = version });
            if (modern && meta![Meta + "clientCapabilities"] is not JsonObject) return Error(id, -32602, $"Missing _meta[\"{Meta}clientCapabilities\"]");

            switch (method)
            {
                case "ping":
                    return Result(id, new JsonObject(), modern);
                case "server/discover":
                    return Result(id, new JsonObject
                    {
                        ["supportedVersions"] = Versions(), ["capabilities"] = Capabilities(), ["instructions"] = AgentToolList.Instructions,
                        ["_meta"] = new JsonObject { [Meta + "serverInfo"] = Info() },
                    }, modern, true);
                case "tools/list":
                    return Result(id, new JsonObject { ["tools"] = AgentToolList.Tools() }, modern, true);
                case "tools/call":
                    var name = Text(p["name"]);
                    if (name == null || !AgentToolList.Names.Contains(name)) return Error(id, -32602, "Unknown tool: " + name);
                    return Result(id, await call(name, p["arguments"]?.DeepClone() as JsonObject ?? new JsonObject()), modern);
                default:
                    return Error(id, -32601, "Method not found: " + method);
            }
        }
        catch (Exception ex) { return Error(id, -32603, ex.Message); }
    }

    private static string? Text(JsonNode? n) => n is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    private static JsonArray Versions() => new(JsonValue.Create(Modern));

    private static JsonObject Capabilities() => new() { ["tools"] = new JsonObject() };

    private static JsonObject Info() => new()
    {
        ["name"] = "screenshooter", ["title"] = "Screenshooter", ["version"] = typeof(McpServer).Assembly.GetName().Version?.ToString(3) ?? "0.0.0",
    };

    private static JsonObject Result(JsonNode? id, JsonObject result, bool modern = false, bool cacheable = false)
    {
        if (modern) result["resultType"] = "complete";
        if (modern && cacheable)
        {
            result["ttlMs"] = 300000;
            result["cacheScope"] = "public";
        }
        return new() { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["result"] = result };
    }

    private static JsonObject Error(JsonNode? id, int code, string text, JsonObject? data = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = text };
        if (data != null) error["data"] = data;
        return new() { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["error"] = error };
    }
}
