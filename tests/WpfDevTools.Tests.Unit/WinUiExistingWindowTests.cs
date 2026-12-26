using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Interop;
using WpfDevTools.Mcp.Server.WinUI;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfFact]
    public void ExistingWinUiSelectionRequiresItsServerLifetimeAndOriginalRecord()
    {
        var window = CreateWindow();
        try
        {
            using var host = Process.GetCurrentProcess();
            int id = host.Id;
            long started = host.StartTime.ToFileTimeUtc();
            long hwnd = new WindowInteropHelper(window).Handle.ToInt64();
            long deadline = Environment.TickCount64 + 60000;
            object Selection(int server, long generation, long expires, string root = "39") =>
                new { ServerId = server, ServerStarted = generation, Expires = expires, Root = root };

            FileStream Publish(object? existing, string prefix = "existing-winui-", string? surfaceRoot = null)
            {
                var path = Path.Combine(AppContext.BaseDirectory, $"{prefix}{Guid.NewGuid():N}.lease");
                var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read | FileShare.Delete,
                    4096, FileOptions.DeleteOnClose);
                stream.Write(JsonSerializer.SerializeToUtf8Bytes(new
                {
                    Id = id, Started = started, Executable = host.MainModule!.FileName, Window = hwnd,
                    Cli = Path.Join(AppContext.BaseDirectory, "winapp.exe"), Existing = existing, SurfaceRoot = surfaceRoot
                }));
                stream.Flush();
                return stream;
            }

            object current = Selection(id, started, deadline);
            using var legacy = Publish(null, "winui-");
            using var wrong = Publish(current, "winui-");
            using var missing = Publish(null);
            using var other = Publish(Selection(id + 1, started, deadline));
            using var reused = Publish(Selection(id, started - 1, deadline));
            using var expired = Publish(Selection(id, started, Environment.TickCount64));
            using var invalid = Publish(Selection(id, started, deadline, "0"));
            using var active = Publish(current);
            using var pinned = Publish(null, "winui-", "39");
            using var emptyRoot = Publish(null, "winui-", "0");
            using var mixed = Publish(current, surfaceRoot: "39");
            var found = WinUiLease.Discover();
            Assert.Contains(pinned.Name, found.Keys);
            Assert.DoesNotContain(emptyRoot.Name, found.Keys);
            Assert.DoesNotContain(mixed.Name, found.Keys);
            Assert.Contains(active.Name, found.Keys);
            Assert.Contains(legacy.Name, found.Keys);
            foreach (var file in new[] { wrong, missing, other, reused, expired, invalid })
                Assert.DoesNotContain(file.Name, found.Keys);
            var lease = found[active.Name];
            string path = active.Name;
            active.Dispose();
            using var replacement = Publish(current);
            Assert.Contains(replacement.Name, WinUiLease.Discover().Keys);
            Assert.Throws<WinUiFault>(() => lease.Check(path, host));
        }
        finally { window.Close(); }
    }
}
