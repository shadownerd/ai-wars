using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AIWars.Net
{
    public sealed class ToolResult
    {
        public string Text;
        public bool IsError;
        public static ToolResult Ok(string text) => new ToolResult { Text = text, IsError = false };
        public static ToolResult Error(string text) => new ToolResult { Text = text, IsError = true };
    }

    /// <summary>Invoked on the Unity main thread. May complete later (e.g. when a round finishes).</summary>
    public delegate Task<ToolResult> ToolHandler(JObject args, CancellationToken ct);

    /// <summary>
    /// Minimal MCP server (Streamable HTTP transport, JSON responses, tools only) hosted inside Unity.
    /// Lives exactly as long as the GameRunner: starts on Play, stops when Play ends.
    /// HTTP is handled on worker threads; tool handlers run on the main thread via PumpMainThread().
    /// Connect with:  claude mcp add --transport http aiwars http://127.0.0.1:PORT/mcp
    /// </summary>
    public sealed class McpServer : IDisposable
    {
        private sealed class Tool
        {
            public string Name;
            public string Description;
            public JObject Schema;
            public ToolHandler Handler;
        }

        public const string ServerName = "aiwars";
        public const string ServerVersion = "0.2.0";

        public readonly int Port;
        public string Url => $"http://127.0.0.1:{Port}/mcp";
        public bool IsRunning => _running;
        public DateTime LastRequestUtc { get; private set; }
        public int RequestCount { get; private set; }
        public string LastClient { get; private set; } = "";
        public string Instructions = "";
        public TimeSpan ToolTimeout = TimeSpan.FromSeconds(90);

        private readonly Dictionary<string, Tool> _tools = new Dictionary<string, Tool>();
        private readonly List<Tool> _toolOrder = new List<Tool>();
        private readonly ConcurrentQueue<Action> _mainQueue = new ConcurrentQueue<Action>();
        private readonly string _sessionId = Guid.NewGuid().ToString("N");
        private HttpListener _listener;
        private Thread _thread;
        private CancellationTokenSource _cts;
        private volatile bool _running;

        public McpServer(int port) { Port = port; }

        public void RegisterTool(string name, string description, JObject inputSchema, ToolHandler handler)
        {
            var t = new Tool { Name = name, Description = description, Schema = inputSchema ?? EmptySchema(), Handler = handler };
            _tools[name] = t;
            _toolOrder.Add(t);
        }

        public static JObject EmptySchema() => new JObject { ["type"] = "object", ["properties"] = new JObject(), ["additionalProperties"] = false };

        public void Start()
        {
            if (_running) return;
            _cts = new CancellationTokenSource();
            _listener = new HttpListener();
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _listener.Prefixes.Add($"http://localhost:{Port}/");
            _listener.Start();
            _running = true;
            _thread = new Thread(AcceptLoop) { IsBackground = true, Name = "AIWars MCP" };
            _thread.Start();
        }

        public void Dispose()
        {
            if (!_running) return;
            _running = false;
            try { _cts.Cancel(); } catch { }
            try { _listener.Stop(); _listener.Close(); } catch { }
            try { _thread?.Join(500); } catch { }
            _listener = null;
            _thread = null;
        }

        /// <summary>Call every frame from the main thread.</summary>
        public void PumpMainThread()
        {
            int guard = 0;
            while (_mainQueue.TryDequeue(out var a) && guard++ < 256)
            {
                try { a(); }
                catch (Exception e) { Debug.LogException(e); }
            }
        }

        // ------------------------------------------------------------------ HTTP

        private void AcceptLoop()
        {
            while (_running)
            {
                HttpListenerContext ctx;
                try { ctx = _listener.GetContext(); }
                catch (HttpListenerException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (Exception e) { if (_running) Debug.LogWarning("AIWars MCP accept error: " + e.Message); break; }
                ThreadPool.QueueUserWorkItem(_ => Handle(ctx));
            }
        }

        private void Handle(HttpListenerContext ctx)
        {
            try
            {
                RequestCount++;
                LastRequestUtc = DateTime.UtcNow;
                var req = ctx.Request;
                string path = req.Url.AbsolutePath.TrimEnd('/');

                if (path == "" || path == "/")
                {
                    WriteText(ctx, 200, StatusPage(), "text/plain; charset=utf-8");
                    return;
                }
                if (path != "/mcp")
                {
                    WriteText(ctx, 404, "not found", "text/plain");
                    return;
                }

                switch (req.HttpMethod)
                {
                    case "POST":
                        HandlePost(ctx);
                        return;
                    case "DELETE":
                        WriteText(ctx, 200, "", "text/plain");
                        return;
                    case "GET":
                        // No server-initiated stream: tell the client not to expect SSE.
                        ctx.Response.AddHeader("Allow", "POST, DELETE");
                        WriteText(ctx, 405, "method not allowed (no SSE stream; POST JSON-RPC to /mcp)", "text/plain");
                        return;
                    case "OPTIONS":
                        ctx.Response.AddHeader("Allow", "POST, DELETE");
                        WriteText(ctx, 204, "", "text/plain");
                        return;
                    default:
                        WriteText(ctx, 405, "method not allowed", "text/plain");
                        return;
                }
            }
            catch (Exception e)
            {
                try { WriteJson(ctx, 500, RpcError(null, -32603, "server error: " + e.Message)); } catch { }
            }
        }

        private void HandlePost(HttpListenerContext ctx)
        {
            string body;
            using (var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8)) body = reader.ReadToEnd();

            JToken parsed;
            try { parsed = string.IsNullOrWhiteSpace(body) ? null : JToken.Parse(body); }
            catch (JsonException e)
            {
                WriteJson(ctx, 400, RpcError(null, -32700, "parse error: " + e.Message));
                return;
            }
            if (parsed == null)
            {
                WriteJson(ctx, 400, RpcError(null, -32600, "empty body"));
                return;
            }

            var responses = new JArray();
            if (parsed is JArray arr)
            {
                foreach (var item in arr) if (item is JObject o) { var r = Process(o); if (r != null) responses.Add(r); }
            }
            else if (parsed is JObject obj)
            {
                var r = Process(obj);
                if (r != null) responses.Add(r);
            }

            if (responses.Count == 0)
            {
                ctx.Response.AddHeader("Mcp-Session-Id", _sessionId);
                WriteText(ctx, 202, "", "text/plain");
                return;
            }
            ctx.Response.AddHeader("Mcp-Session-Id", _sessionId);
            WriteJson(ctx, 200, parsed is JArray ? (JToken)responses : responses[0]);
        }

        /// <summary>Returns a JSON-RPC response for requests, null for notifications/responses.</summary>
        private JObject Process(JObject msg)
        {
            var id = msg["id"];
            string method = msg.Value<string>("method");
            var prm = msg["params"] as JObject ?? new JObject();
            if (method == null) return null; // a response from the client; nothing to do
            bool isNotification = id == null || id.Type == JTokenType.Null;

            try
            {
                switch (method)
                {
                    case "initialize":
                    {
                        LastClient = prm["clientInfo"]?["name"]?.ToString() ?? "client";
                        string ver = prm.Value<string>("protocolVersion") ?? "2025-03-26";
                        var result = new JObject
                        {
                            ["protocolVersion"] = ver,
                            ["capabilities"] = new JObject { ["tools"] = new JObject { ["listChanged"] = false } },
                            ["serverInfo"] = new JObject { ["name"] = ServerName, ["version"] = ServerVersion },
                        };
                        if (!string.IsNullOrEmpty(Instructions)) result["instructions"] = Instructions;
                        return isNotification ? null : RpcResult(id, result);
                    }
                    case "notifications/initialized":
                    case "notifications/cancelled":
                    case "notifications/roots/list_changed":
                        return null;
                    case "ping":
                        return isNotification ? null : RpcResult(id, new JObject());
                    case "tools/list":
                    {
                        var tools = new JArray();
                        foreach (var t in _toolOrder)
                            tools.Add(new JObject { ["name"] = t.Name, ["description"] = t.Description, ["inputSchema"] = t.Schema });
                        return RpcResult(id, new JObject { ["tools"] = tools });
                    }
                    case "tools/call":
                    {
                        string name = prm.Value<string>("name") ?? "";
                        if (!_tools.TryGetValue(name, out var tool))
                            return RpcError(id, -32602, $"unknown tool '{name}'");
                        var args = prm["arguments"] as JObject ?? new JObject();
                        var res = CallToolBlocking(tool, args);
                        var content = new JArray { new JObject { ["type"] = "text", ["text"] = res.Text ?? "" } };
                        return RpcResult(id, new JObject { ["content"] = content, ["isError"] = res.IsError });
                    }
                    case "resources/list":
                        return RpcResult(id, new JObject { ["resources"] = new JArray() });
                    case "prompts/list":
                        return RpcResult(id, new JObject { ["prompts"] = new JArray() });
                    default:
                        return isNotification ? null : RpcError(id, -32601, $"method not found: {method}");
                }
            }
            catch (Exception e)
            {
                return RpcError(id, -32603, e.Message);
            }
        }

        /// <summary>Runs the handler on the main thread and blocks the worker thread until it completes or times out.</summary>
        private ToolResult CallToolBlocking(Tool tool, JObject args)
        {
            var tcs = new TaskCompletionSource<ToolResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            var ct = _cts.Token;
            _mainQueue.Enqueue(() =>
            {
                try
                {
                    var task = tool.Handler(args, ct);
                    if (task == null) { tcs.TrySetResult(ToolResult.Error("tool returned nothing")); return; }
                    task.ContinueWith(t =>
                    {
                        if (t.IsFaulted) tcs.TrySetResult(ToolResult.Error("tool error: " + (t.Exception?.GetBaseException().Message ?? "unknown")));
                        else if (t.IsCanceled) tcs.TrySetResult(ToolResult.Error("cancelled"));
                        else tcs.TrySetResult(t.Result);
                    }, TaskContinuationOptions.ExecuteSynchronously);
                }
                catch (Exception e)
                {
                    tcs.TrySetResult(ToolResult.Error("tool error: " + e.Message));
                }
            });

            if (!tcs.Task.Wait(ToolTimeout))
                return ToolResult.Error($"timeout after {ToolTimeout.TotalSeconds:0}s (game paused or still simulating?). Call get_status, then wait_for_turn.");
            return tcs.Task.Result;
        }

        // ------------------------------------------------------------------ helpers

        private string StatusPage()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"AI Wars MCP server {ServerVersion}");
            sb.AppendLine($"endpoint: {Url}  (Streamable HTTP, POST JSON-RPC)");
            sb.AppendLine($"requests: {RequestCount}  last client: {LastClient}");
            sb.AppendLine("tools:");
            foreach (var t in _toolOrder) sb.AppendLine($"  {t.Name} - {t.Description}");
            sb.AppendLine();
            sb.AppendLine($"Claude Code:  claude mcp add --transport http aiwars {Url}");
            return sb.ToString();
        }

        private static JObject RpcResult(JToken id, JToken result) => new JObject { ["jsonrpc"] = "2.0", ["id"] = id ?? JValue.CreateNull(), ["result"] = result };
        private static JObject RpcError(JToken id, int code, string message) => new JObject { ["jsonrpc"] = "2.0", ["id"] = id ?? JValue.CreateNull(), ["error"] = new JObject { ["code"] = code, ["message"] = message } };

        private static void WriteJson(HttpListenerContext ctx, int status, JToken json)
        {
            WriteText(ctx, status, json.ToString(Formatting.None), "application/json; charset=utf-8");
        }

        private static void WriteText(HttpListenerContext ctx, int status, string text, string contentType)
        {
            var bytes = Encoding.UTF8.GetBytes(text ?? "");
            var resp = ctx.Response;
            resp.StatusCode = status;
            resp.ContentType = contentType;
            resp.ContentLength64 = bytes.Length;
            if (bytes.Length > 0) resp.OutputStream.Write(bytes, 0, bytes.Length);
            resp.OutputStream.Close();
        }
    }
}
