using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Imnita.CastingPlaybackReporting;

public sealed class Observer(Capture capture, CastLedger ledger) : IAsyncResourceFilter
{
    public static bool UserId(ClaimsPrincipal principal, out Guid user)
    {
        user = default;
        return principal.Identity?.IsAuthenticated == true &&
            principal.FindFirst("Jellyfin-IsApiKey")?.Value == "False" &&
            Guid.TryParse(principal.FindFirst("Jellyfin-UserId")?.Value, out user) && user != Guid.Empty;
    }

    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var id = capture.Active;
        if ((id != 0 || Plugin.Tracking) && !Plugin.Conflict && context.ActionDescriptor is ControllerActionDescriptor action)
        {
            try { Attach(context.HttpContext, action, id); }
            catch (Exception) { /* Diagnostics must never interrupt delivery. */ }
        }
        await next();
    }

    private void Attach(HttpContext http, ControllerActionDescriptor action, long id)
    {
        var req = http.Request;
        var res = http.Response;
        var hls = action.ControllerName == "DynamicHls" && action.MethodInfo.Name == "GetHlsVideoSegment";
        if (!hls && !(action.ControllerName == "Videos" &&
            action.MethodInfo.Name is "GetVideoStream" or "GetVideoStreamByContainer")) return;
        if (!HttpMethods.IsGet(req.Method) || !UserId(http.User, out var user) ||
            !Guid.TryParse(req.RouteValues["itemId"]?.ToString(), out var item) ||
            req.Query.ContainsKey("download")) return;
        int? segment = null;
        if (hls)
        {
            if (!int.TryParse(req.RouteValues["segmentId"]?.ToString(), out var number) || number < 0) return;
            segment = number;
        }

        var device = http.User.FindFirst("Jellyfin-DeviceId")?.Value ?? "";
        var source = req.Query["MediaSourceId"].ToString();
        var cast = Plugin.Tracking && hls && req.Headers.UserAgent.ToString().Contains("CrKey", StringComparison.OrdinalIgnoreCase);
        Guid.TryParse(req.Query["PlaySessionId"].ToString(), out var play);
        if (!cast && id == 0) return;
        var request = Guid.NewGuid().ToString("N")[..12];
        var state = 0;
        void Finish(string kind)
        {
            if (Interlocked.CompareExchange(ref state, 2, 1) == 1 && !Plugin.Conflict)
            {
                if (id != 0) capture.Record(id, (ms, _) => new(ms, kind, request));
                if (cast && kind == "complete" && Plugin.Tracking && segment.HasValue)
                    ledger.Delivered(play, user, item, device, source, segment.Value);
            }
        }
        var token = http.RequestAborted;
        res.OnStarting(() =>
        {
            try
            {
                if (!Plugin.Conflict && res.StatusCode is 200 or 206 &&
                    res.ContentLength is not (>= 0 and < 4096) &&
                    !res.Headers.ContentDisposition.ToString().Contains("attachment", StringComparison.OrdinalIgnoreCase))
                {
                    var ua = req.Headers.UserAgent.ToString();
                    var hint = ua.Contains("CrKey", StringComparison.OrdinalIgnoreCase) ? "CrKey" :
                        ua.Contains("Chromecast", StringComparison.OrdinalIgnoreCase) ? "Chromecast" : "unknown";
                    if (id != 0) capture.Record(id, (ms, hash) => new(ms, hls ? "hls" : "direct", request, res.StatusCode,
                        hash("user", user.ToString("N")), hash("item", item.ToString("N")),
                        hash("device", http.User.FindFirst("Jellyfin-DeviceId")?.Value ?? ""),
                        hash("play", req.Query["PlaySessionId"].ToString()),
                        hash("source", req.Query["MediaSourceId"].ToString()), segment,
                        res.StatusCode == 206 ? "partial" : "full", hint));
                    Volatile.Write(ref state, 1);
                    res.RegisterForDispose(token.Register(() => Finish("abort")));
                }
            }
            catch (Exception) { /* Fail open without logging request data. */ }
            return Task.CompletedTask;
        });
        res.OnCompleted(() => { Finish(token.IsCancellationRequested ? "abort" : "complete"); return Task.CompletedTask; });
    }
}
