using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sidekick;

internal sealed partial class Overlay
{
    private PassiveBridge? passives;
    private CancellationTokenSource? passiveRequest;

    private void ResetPassives()
    {
        passives = null;
        passiveRequest?.Cancel();
        passiveRequest = null;
    }

    private async void ReceivePassives(JsonElement message, int length)
    {
        try
        {
            var args = message.GetProperty("args");
            if (args.ValueKind != JsonValueKind.Array || args.GetArrayLength() == 0 || args[0].ValueKind != JsonValueKind.String) return;
            var reply = args[0].GetString()!;
            if (!Regex.IsMatch(reply, @"\Apassives:[1-9][0-9]{0,15}\z")) return;
            if (passiveRequest != null) { Send(reply, PassiveBridge.Error("busy")); return; }
            var generation = documentId;
            var bridge = passives ??= new(Store.Folder, tools.ClickKey);
            using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            passiveRequest = request;
            try
            {
                var result = await bridge.RequestAsync(message, length, campaign.PassivePlan, request.Token);
                if (generation == documentId && !lifetime.IsCancellationRequested)
                    Send(reply, bridge == passives ? result : PassiveBridge.Error("cancelled"));
            }
            finally { if (passiveRequest == request) passiveRequest = null; }
        }
        catch (Exception ex) { Trace.TraceError("Passive transport: {0}", ex.GetType().Name); }
    }
}
