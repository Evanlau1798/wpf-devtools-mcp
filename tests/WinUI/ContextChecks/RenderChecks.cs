using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ContextChecks;

internal static class RenderChecks
{
    internal static async Task Verify(StackPanel parent, Client client)
    {
        var field = new Border { Height = 6, Width = 10 };
        parent.Children.Insert(0, field);
        int independent = 0;
        void Seen(object? sender, RenderedEventArgs args) => independent++;
        CompositionTarget.Rendered += Seen;
        try
        {
            var request = client.RenderStats();
            while (!request.IsCompleted)
            {
                field.Width = field.Width == 10 ? 20 : 10;
                await Task.Delay(50);
            }
            var sample = await request;
            int callbacks = sample.GetProperty("callbacks").GetInt32();
            if (sample.GetProperty("framework").GetString() != "winui" ||
                sample.GetProperty("eventName").GetString() != "Rendered" ||
                sample.GetProperty("scope").GetString() != "uiThread" ||
                sample.GetProperty("presentation").GetString() != "unknown" ||
                sample.GetProperty("visualCount").GetInt32() < 2 ||
                sample.GetProperty("sampleMs").GetDouble() < 990 ||
                callbacks < 2 || callbacks > independent ||
                sample.GetProperty("frameDurationMs").GetProperty("count").GetInt32() != callbacks ||
                sample.GetProperty("intervalMs").GetProperty("count").GetInt32() != callbacks - 1 ||
                sample.TryGetProperty("fps", out _)) throw new InvalidOperationException("Render callback mismatch.");
        }
        finally
        {
            CompositionTarget.Rendered -= Seen;
            parent.Children.Remove(field);
        }
    }
}
