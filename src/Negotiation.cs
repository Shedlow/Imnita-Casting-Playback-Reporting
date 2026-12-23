using Jellyfin.Api.Controllers;
using Jellyfin.Api.Models.MediaInfoDtos;
using Jellyfin.Data.Enums;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Entities;
using Jellyfin.Data.Queries;
using MediaBrowser.Controller.Devices;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Dlna;
using MediaBrowser.Model.MediaInfo;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Imnita.CastingPlaybackReporting;

public sealed class Negotiation(CastLedger ledger, IDeviceManager devices, ISessionManager sessions, IUserManager users, ILibraryManager library) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        Sender? sender = null;
        var smartRetry = false;
        try
        {
            if ((Plugin.Reporting || Plugin.Mode > 0) && context.Controller is MediaInfoController &&
                context.ActionDescriptor is ControllerActionDescriptor { MethodInfo.Name: "GetPostedPlaybackInfo" } &&
                context.ActionArguments.TryGetValue("playbackInfoDto", out var dto) &&
                dto is PlaybackInfoDto { DeviceProfile.Name: "Moonfin Chromecast" } body &&
                context.ActionArguments["itemId"] is Guid item && Observer.UserId(context.HttpContext.User, out var user) &&
                (body.UserId == null || body.UserId == user) &&
                (!context.ActionArguments.TryGetValue("userId", out var other) || other == null || other.Equals(user)))
            {
                var principal = context.HttpContext.User;
                var device = principal.FindFirst("Jellyfin-DeviceId")?.Value;
                var token = principal.FindFirst("Jellyfin-Token")?.Value;
                if (!string.IsNullOrEmpty(token) && !string.IsNullOrEmpty(device))
                {
                    var record = devices.GetDevices(new DeviceQuery { AccessToken = token }).Items.SingleOrDefault();
                    var session = sessions.Sessions.SingleOrDefault(s => s.UserId == user && s.DeviceId == device);
                    if (record?.UserId == user && record.DeviceId == device && Moonfin(record.AppName) &&
                        session != null && Moonfin(session.Client) && !string.IsNullOrEmpty(session.Id))
                    {
                        sender = new(user, device, session.Id, item, record.Id);
                        if (Plugin.Mode > 0 && body.EnableTranscoding != false &&
                            (!context.ActionArguments.TryGetValue("enableTranscoding", out var enabled) || !Equals(enabled, false)))
                        {
                            var account = users.GetUserById(user);
                            var mode = Plugin.Mode;
                            if (account != null && account.HasPermission(PermissionKind.EnableVideoPlaybackTranscoding) &&
                                account.HasPermission(PermissionKind.EnableAudioPlaybackTranscoding) &&
                                library.GetItemById<Video>(item, account) != null)
                            {
                                var force = mode == 3 || (mode is 1 or 2 or 4 && ledger.Retry(sender, mode == 4));
                                if ((force || mode == 2) && Constrain(body.DeviceProfile, mode == 4) && force)
                                {
                                    foreach (var key in new[] { "enableDirectPlay", "enableDirectStream", "allowVideoStreamCopy", "allowAudioStreamCopy" })
                                        context.ActionArguments[key] = false;
                                    smartRetry = mode == 4;
                                }
                            }
                        }
                    }
                }
            }
        }
        catch (Exception) { sender = null; }
        var result = await next();
        try
        {
            if (sender != null && Plugin.Tracking && result.Exception == null &&
                result.Result is ObjectResult { StatusCode: null or 200, Value: PlaybackInfoResponse info } &&
                info.ErrorCode == null && Guid.TryParse(info.PlaySessionId, out var play))
                ledger.Negotiate(play, sender, info.MediaSources.Select(s => s.Id)
                    .Where(id => !string.IsNullOrWhiteSpace(id)).ToArray(), smartRetry);
        }
        catch (Exception) { /* Observation must never break negotiation. */ }
    }

    internal static bool Moonfin(string? name) => name?.StartsWith("Moonfin", StringComparison.OrdinalIgnoreCase) == true;

    // Only modify the model-bound request profile. Preserve the sender's bitrate and stricter limits.
    internal static bool Constrain(DeviceProfile profile, bool smartDisplay)
    {
        var hls = profile.TranscodingProfiles.FirstOrDefault(t => t.Type == DlnaProfileType.Video &&
            t.Protocol == MediaStreamProtocol.hls && t.VideoCodec == "h264" && t.AudioCodec.Split(',').Contains("aac"));
        if (hls == null) return false;
        var video = new TranscodingProfile(hls) { AudioCodec = "aac", MaxAudioChannels = "2" };
        var direct = profile.DirectPlayProfiles.Where(p => p.Type != DlnaProfileType.Video ||
            (p.SupportsVideoCodec("h264") && p.SupportsAudioCodec("aac") && p.SupportsContainer("mp4")))
            .Select(p => p.Type != DlnaProfileType.Video ? p :
                new DirectPlayProfile { Type = DlnaProfileType.Video, Container = "mp4", VideoCodec = "h264", AudioCodec = "aac" })
            .ToArray();
        var transcodes = profile.TranscodingProfiles.Where(p => p.Type != DlnaProfileType.Video).Append(video).ToArray();
        static ProfileCondition Max(ProfileConditionValue key, string value) =>
            new(ProfileConditionType.LessThanEqual, key, value, false);
        var limits = new CodecProfile
        {
            Type = CodecType.Video, Codec = "h264",
            Conditions = [Max(ProfileConditionValue.Width, smartDisplay ? "1280" : "1920"),
                Max(ProfileConditionValue.Height, smartDisplay ? "720" : "1080"),
                Max(ProfileConditionValue.VideoBitDepth,"8"), Max(ProfileConditionValue.VideoLevel,"41")]
        };
        if (smartDisplay)
            limits.Conditions = [.. limits.Conditions, Max(ProfileConditionValue.VideoFramerate, "30")];
        var stereo = new CodecProfile { Type = CodecType.VideoAudio, Codec = "aac",
            Conditions = [Max(ProfileConditionValue.AudioChannels,"2")] };
        CodecProfile[] codecs = [.. profile.CodecProfiles, limits, stereo];
        profile.TranscodingProfiles = transcodes;
        profile.DirectPlayProfiles = direct;
        profile.CodecProfiles = codecs;
        return true;
    }
}
