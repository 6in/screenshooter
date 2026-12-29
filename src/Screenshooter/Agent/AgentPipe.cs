using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using Screenshooter.Models;

namespace Screenshooter.Agent;

/// <summary>
/// AI が起動した「--mcp」のプロセスと、起動中のアプリをつなぐ。1回の接続で、1行の依頼に1行で答える。
/// 同じ Windows ユーザーのプロセスだけが接続できる。
/// </summary>
public sealed class AgentPipe : IDisposable
{
    /// <summary>アプリの更新や削除のときに、待機中の「--mcp」のプロセスを終わらせる合図（installer/Screenshooter.iss から送る）。</summary>
    public const string ExitSignal = "Screenshooter-Mcp-Exit";

    private static string DefaultName => "Screenshooter-Agent-" + AppSettings.InstanceId;

    /// <summary>後から起動したアプリが、受け取った画像ファイルの場所を起動中のアプリへ渡すための名前。AI の操作の許可とは関係なく使う。</summary>
    public static string FilesName => "Screenshooter-Files-" + AppSettings.InstanceId;

    private readonly string _name;
    private readonly Func<string, JsonObject, Task<JsonObject>> _handle;
    private readonly CancellationTokenSource _stop = new();

    /// <param name="handle">道具の名前と引数を受け取り、結果を返す。</param>
    public AgentPipe(Func<string, JsonObject, Task<JsonObject>> handle, string? name = null)
    {
        (_handle, _name) = (handle, name ?? DefaultName);
        _ = Task.Run(AcceptAsync);
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(_name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_stop.Token);
                _ = ServeAsync(pipe);
            }
            catch (OperationCanceledException) { pipe?.Dispose(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                pipe?.Dispose();
                try { await Task.Delay(1000, _stop.Token); } catch (OperationCanceledException) { }
            }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        using (pipe)
        {
            try
            {
                using var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 4096, true);
                if (await reader.ReadLineAsync(_stop.Token) is not { } line) return;
                JsonObject reply;
                try
                {
                    var request = JsonNode.Parse(line)!.AsObject();
                    reply = await _handle((string)request["tool"]!, request["arguments"]!.DeepClone().AsObject());
                }
                catch (Exception ex) when (ex is not (IOException or OperationCanceledException)) { reply = AgentTools.Failure("依頼の形式が違います。"); }
                await pipe.WriteAsync(Encoding.UTF8.GetBytes(reply.ToJsonString() + "\n"), _stop.Token);
                await reader.ReadLineAsync(_stop.Token); // 相手が読み終えて閉じるのを待つ
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException) { } // 相手がいなくなった
        }
    }

    public void Dispose() => _stop.Cancel();

    // ---- AI 側のプロセス ----

    public static async Task<JsonObject> SendAsync(string tool, JsonObject arguments, string? name = null, int timeout = 2000)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", name ?? DefaultName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(timeout);
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(new JsonObject { ["tool"] = tool, ["arguments"] = arguments }.ToJsonString() + "\n"));
            using var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 65536, true);
            if (await reader.ReadLineAsync() is { } line) return JsonNode.Parse(line)!.AsObject();
            return AgentTools.Failure("Screenshooter との接続が途中で切れました。もう一度試してください。");
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return AgentTools.Failure("Screenshooter に接続できません。アプリを起動し、設定の「AI エージェントからの操作を許可する」をオンにするよう、利用者に伝えてください。");
        }
    }

    /// <summary>「--mcp」で起動したときの処理。入力が閉じられるか、終了の合図が来るまで続ける。</summary>
    public static async Task RunBridgeAsync()
    {
        using var exit = new EventWaitHandle(false, EventResetMode.ManualReset, ExitSignal);
        var server = new McpServer((tool, arguments) => SendAsync(tool, arguments)).RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput());
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var wait = ThreadPool.RegisterWaitForSingleObject(exit, (_, _) => signal.TrySetResult(), null, -1, true);
        await Task.WhenAny(server, signal.Task);
        wait.Unregister(null);
    }
}
