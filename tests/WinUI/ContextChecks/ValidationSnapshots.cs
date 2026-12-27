using WpfDevTools.WinUI;

namespace ContextChecks;

internal static class ValidationSnapshots
{
    internal static async Task Verify(Client client, WinUiValidation form, Action changeRecord, bool prior)
    {
        string id = await client.Select("validationKey", "Amount");
        // Earlier SDKs enumerate processes on each peer check. Calibrate the test stimulus
        // against a full observation so the temporary issue spans more than one poll.
        int phaseMs = 340;
        if (prior)
        {
            var baseline = await client.SampleValidation(id);
            double duration = baseline.GetProperty("samples")[5].GetProperty("endMs").GetDouble();
            phaseMs = Math.Max(phaseMs, (int)(duration / 3));
        }
        var work = form.Begin();
        var observe = client.SampleValidation(id);
        await Task.Delay(phaseMs);
        if (!form.Publish(work, new ValidationIssue(11, Rule.Range, IssueKind.Field, "Amount")))
            throw new InvalidOperationException("Validation was superseded.");
        await Task.Delay(phaseMs);
        if (!form.Publish(form.Begin())) throw new InvalidOperationException("The correction did not publish.");
        var result = await observe;
        var samples = result.GetProperty("samples").EnumerateArray().ToArray();
        var last = result.GetProperty("current");
        if (samples.Length != 6 || samples[0].GetProperty("state").GetString() != "Pending" ||
            !samples.Any(s => s.GetProperty("errors").EnumerateArray().Any(e => e.GetProperty("id").GetInt32() == 11)) ||
            last.GetProperty("state").GetString() != "Published" || last.GetProperty("errors").GetArrayLength() != 0)
            throw new InvalidOperationException("The app's temporary failure did not match the samples.");

        var stale = client.SampleValidation(id, "StaleElement");
        await Task.Delay(290);
        changeRecord();
        var rejected = await stale;
        if (rejected.TryGetProperty("samples", out _) || rejected.TryGetProperty("current", out _))
            throw new InvalidOperationException("Partial data survived a record change.");
        Console.WriteLine("WinUI validation: pending, temporary issue 11, correction, stale sample refusal.");
    }
}
