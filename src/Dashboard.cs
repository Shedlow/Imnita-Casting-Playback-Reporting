using Jellyfin.Api.Controllers;
using Jellyfin.Api.WebSocketListeners;
using Jellyfin.Data;
using Jellyfin.Data.Queries;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Devices;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Library;
using MediaBrowser.Model.Session;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Logging;

namespace Imnita.CastingPlaybackReporting;

public sealed class Dashboard(CastLedger ledger, IUserManager users, ILibraryManager library,
    IImageProcessor images, IDeviceManager devices, ITranscodeManager jobs,
    ISessionManager sessions, IServerApplicationHost host)
{
    public sealed record Shown(CastLedger.Stream Stream, SessionInfoDto Idle);
    public bool IsAdmin(Guid id) => users.GetUserById(id) is { } u &&
        !u.HasPermission(PermissionKind.IsDisabled) && u.HasPermission(PermissionKind.IsAdministrator);

    public SessionInfoDto[] Project(SessionInfoDto[] input, Guid viewer, Dictionary<string, Shown>? previous = null)
    {
        var candidates = Plugin.Reporting ? ledger.Streams() : [];
        if (candidates.Length == 0 && previous is not { Count: > 0 }) return input;
        var output = input.ToList();
        var now = DateTime.UtcNow;
        var active = new HashSet<string>();
        var rich = Plugin.RichCards;
        foreach (var stream in candidates)
        {
            var candidate = stream.Sender;
            var matches = input.Where(s => string.Equals(s.DeviceId, candidate.Device, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length > 1) continue;
            var user = users.GetUserById(candidate.User);
            if (user == null || user.HasPermission(PermissionKind.IsDisabled)) continue;
            // Revalidate the exact login that negotiated the cast, including after logout.
            var registration = devices.GetDevices(new DeviceQuery { DeviceId = candidate.Device, UserId = candidate.User })
                .Items.FirstOrDefault(d => d.Id == candidate.Registration && Negotiation.Moonfin(d.AppName));
            if (registration == null) continue;
            var session = matches.SingleOrDefault();
            var holding = session == null;
            if (holding)
            {
                // A closed sender socket can remove the session even as the receiver
                // fetches segments. Do not re-add sessions omitted by a server filter.
                if (sessions.Sessions.Any(s => string.Equals(s.DeviceId, candidate.Device, StringComparison.OrdinalIgnoreCase)
                    || (s.UserId == candidate.User && s.NowPlayingItem?.Id == candidate.Item))) continue;
                if (previous != null && previous.TryGetValue(candidate.Device, out var prior) && prior.Stream == stream)
                    session = prior.Idle;
                else if (rich)
                    session = new SessionInfoDto { Id = candidate.Session, DeviceId = candidate.Device,
                        DeviceName = registration.DeviceName, Client = registration.AppName, ApplicationVersion = registration.AppVersion,
                        ServerId = host.SystemId, UserId = user.Id, UserName = user.Username };
            }
            if (session == null || session.DeviceId != candidate.Device) continue;
            if (session.Id != candidate.Session || session.UserId != candidate.User ||
                !Negotiation.Moonfin(session.Client) || session.NowPlayingItem != null ||
                input.Any(s => s.UserId == candidate.User && s.NowPlayingItem?.Id == candidate.Item)) continue;
            var item = library.GetItemById<Video>(candidate.Item, user);
            if (item == null || item.GetPlayAccess(user) != PlayAccess.Full) continue;
            if (viewer != user.Id && library.GetItemById<Video>(candidate.Item, viewer) == null) continue;
            var title = item is Episode ep && ep.SeriesName != null && ep.ParentIndexNumber.HasValue && ep.IndexNumber.HasValue
                ? $"{ep.SeriesName} S{ep.ParentIndexNumber:00}E{ep.IndexNumber:00}" : item.Name;
            var copy = Copy(session, now);
            if (rich)
            {
                try { Decorate(copy, item, stream); }
                catch (Exception) { copy = Copy(session, now); }
            }
            if (copy.NowPlayingItem == null) copy.DeviceName = $"{session.DeviceName} • Cast inferred • {title}";
            if (holding) output.Add(copy);
            else output[Array.IndexOf(input, session)] = copy;
            active.Add(candidate.Device);
            if (previous != null)
                previous[candidate.Device] = new(stream, new SessionInfoDto { Id = session.Id, DeviceId = session.DeviceId,
                    DeviceName = session.DeviceName, Client = session.Client, ApplicationVersion = session.ApplicationVersion,
                    ServerId = session.ServerId, UserId = session.UserId, UserName = session.UserName });
        }

        // Jellyfin Web merges by device. Omission alone leaves an inferred label cached.
        if (previous != null)
        {
            foreach (var device in previous.Keys.Except(active).ToArray())
            {
                var index = Array.FindIndex(input, s => s.DeviceId == device);
                if (index < 0) output.Add(Copy(previous[device].Idle, now));
                else if (input[index].NowPlayingItem == null) output[index] = Copy(input[index], now);
                previous.Remove(device);
            }
        }
        return output.ToArray();
    }

    // A read-only list for JellyHub, which signs in with a server API key. Session
    // results are never edited for it. Contains no addresses, tokens or play IDs.
    // A signed-in administrator only sees titles their own account may see.
    public object[] Active(Guid? viewer)
    {
        var list = new List<object>();
        foreach (var timed in ledger.TimedStreams())
        {
            // One unreadable cast must not hide the others.
            try { if (Describe(timed, viewer) is { } cast) list.Add(cast); }
            catch (Exception) { }
        }
        return list.ToArray();
    }

    private object? Describe(CastLedger.Timed timed, Guid? viewer)
    {
        var sender = timed.Stream.Sender;
        var user = users.GetUserById(sender.User);
        if (user == null || user.HasPermission(PermissionKind.IsDisabled)) return null;
        var login = devices.GetDevices(new DeviceQuery { DeviceId = sender.Device, UserId = sender.User })
            .Items.FirstOrDefault(d => d.Id == sender.Registration && Negotiation.Moonfin(d.AppName));
        if (login == null) return null;
        // Playback Jellyfin already reports takes precedence.
        if (sessions.Sessions.Any(s => s.UserId == sender.User && s.NowPlayingItem is { } playing &&
            (string.Equals(s.DeviceId, sender.Device, StringComparison.OrdinalIgnoreCase) || playing.Id == sender.Item))) return null;
        var item = library.GetItemById<Video>(sender.Item, user);
        if (item == null || item.GetPlayAccess(user) != PlayAccess.Full) return null;
        if (viewer is { } admin && admin != user.Id && library.GetItemById<Video>(sender.Item, admin) == null) return null;
        var ep = item as Episode;
        var job = Job(timed.Stream);
        var info = job == null ? null : sessions.Sessions.FirstOrDefault(s => s.Id == sender.Session && s.UserId == sender.User)?.TranscodingInfo;
        return new
        {
            UserId = user.Id.ToString("N"), UserName = user.Username, DeviceId = sender.Device, login.DeviceName,
            Client = login.AppName, ApplicationVersion = login.AppVersion,
            ItemId = item.Id.ToString("N"), item.Name, Type = item.GetBaseItemKind().ToString(), item.ProductionYear, item.RunTimeTicks,
            SeriesId = ep?.SeriesId.ToString("N"), ep?.SeriesName, ep?.ParentIndexNumber, ep?.IndexNumber, ep?.IndexNumberEnd,
            StartedSecondsAgo = (int)timed.Started, LastVideoSecondsAgo = (int)timed.LastSegment,
            Converting = info == null ? null : new { info.VideoCodec, info.AudioCodec, info.Width, info.Height, info.IsVideoDirect,
                info.IsAudioDirect, Bitrate = job!.BitRate ?? info.Bitrate, Reasons = info.TranscodeReasons.ToString() }
        };
    }

    private TranscodingJob? Job(CastLedger.Stream stream)
    {
        var job = jobs.GetTranscodingJob(stream.Play.ToString("N"));
        return job == null || job.HasExited || job.DeviceId != stream.Sender.Device ||
            !Guid.TryParse(job.PlaySessionId, out var play) || play != stream.Play ||
            !string.Equals(job.MediaSource?.Id, stream.Source, StringComparison.OrdinalIgnoreCase) ? null : job;
    }

    private void Decorate(SessionInfoDto copy, Video item, CastLedger.Stream stream)
    {
        var ep = item as Episode;
        var display = new BaseItemDto
        {
            Id = item.Id, ServerId = copy.ServerId, Name = item.Name, Type = item.GetBaseItemKind(),
            MediaType = item.MediaType, ProductionYear = item.ProductionYear, RunTimeTicks = item.RunTimeTicks,
            SeriesName = ep?.SeriesName, ParentIndexNumber = ep?.ParentIndexNumber,
            IndexNumber = ep?.IndexNumber, IndexNumberEnd = ep?.IndexNumberEnd, ImageTags = []
        };
        foreach (var type in new[] { ImageType.Backdrop, ImageType.Thumb, ImageType.Primary })
        {
            var image = item.GetImageInfo(type, 0);
            if (image == null) continue;
            var tag = images.GetImageCacheTag(item, image);
            if (string.IsNullOrEmpty(tag)) continue;
            if (type == ImageType.Backdrop) display.BackdropImageTags = [tag];
            else display.ImageTags[type] = tag;
        }

        // The web client unconditionally renders a clock and reads PlayState on Info.
        // No position or remote controls can be inferred from segment requests.
        copy.NowPlayingItem = display;
        copy.PlayState = new PlayerStateInfo();
        copy.DeviceName = $"{copy.DeviceName} • Cast inferred • Position unknown";
        copy.SupportsRemoteControl = copy.SupportsMediaControl = false;
        copy.SupportedCommands = [];
        copy.Capabilities = null;
        copy.NowPlayingQueue = null;
        copy.PlaylistItemId = null;
        var info = copy.TranscodingInfo;
        copy.TranscodingInfo = null;
        if (info == null) return;
        if (Job(stream) is not { } job) return;
        copy.TranscodingInfo = new TranscodingInfo
        {
            VideoCodec = info.VideoCodec, AudioCodec = info.AudioCodec, AudioChannels = info.AudioChannels,
            Container = info.Container, IsVideoDirect = info.IsVideoDirect, IsAudioDirect = info.IsAudioDirect,
            Width = info.Width, Height = info.Height, Framerate = job.Framerate,
            Bitrate = job.BitRate ?? info.Bitrate, TranscodeReasons = info.TranscodeReasons
        };
        if (!info.IsVideoDirect && !string.IsNullOrEmpty(info.VideoCodec)) copy.PlayState.PlayMethod = PlayMethod.Transcode;
    }

    private static SessionInfoDto Copy(SessionInfoDto s, DateTime now) => new()
    {
        Id = s.Id, UserId = s.UserId, UserName = s.UserName, DeviceId = s.DeviceId, DeviceName = s.DeviceName,
        Client = s.Client, ApplicationVersion = s.ApplicationVersion, DeviceType = s.DeviceType, LastActivityDate = now,
        LastPausedDate = s.LastPausedDate, LastPlaybackCheckIn = s.LastPlaybackCheckIn, ServerId = s.ServerId,
        AdditionalUsers = s.AdditionalUsers?.ToArray(), PlayableMediaTypes = s.PlayableMediaTypes.ToArray(),
        HasCustomDeviceName = s.HasCustomDeviceName, IsActive = s.IsActive, UserPrimaryImageTag = s.UserPrimaryImageTag,
        PlayState = s.PlayState, Capabilities = s.Capabilities, RemoteEndPoint = s.RemoteEndPoint,
        NowViewingItem = s.NowViewingItem, NowPlayingItem = s.NowPlayingItem, TranscodingInfo = s.TranscodingInfo,
        SupportsMediaControl = s.SupportsMediaControl, SupportsRemoteControl = s.SupportsRemoteControl,
        NowPlayingQueue = s.NowPlayingQueue?.ToArray(), PlaylistItemId = s.PlaylistItemId,
        SupportedCommands = s.SupportedCommands.ToArray()
    };
}

public sealed class SessionResults(Dashboard dashboard) : IAsyncResultFilter
{
    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        try
        {
            var request = context.HttpContext.Request;
            if (Plugin.Reporting && context.Controller is SessionController &&
                context.ActionDescriptor is ControllerActionDescriptor { MethodInfo.Name: "GetSessions" } &&
                request.Query.Count == 1 && request.Query["activeWithinSeconds"].ToString() == "960" &&
                context.Result is OkObjectResult { Value: IReadOnlyList<SessionInfoDto> data } ok &&
                Observer.UserId(context.HttpContext.User, out var id) && dashboard.IsAdmin(id))
                ok.Value = dashboard.Project(data.ToArray(), id);
        }
        catch (Exception) { /* Keep the stock authorized result. */ }
        await next();
    }
}

public sealed class CastSessions : SessionInfoWebSocketListener
{
    private readonly Dashboard dashboard;
    private readonly CastLedger ledger;
    private readonly ISessionManager sessions;
    private readonly Timer timer;
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IWebSocketConnection, Dictionary<string, Dashboard.Shown>> shown = new();
    private CastLedger.Stream[] last = [];
    private bool rich;
    private long refreshed;
    private int running;

    public CastSessions(ILogger<SessionInfoWebSocketListener> logger, ISessionManager sessions, Dashboard dashboard,
        CastLedger ledger) : base(logger, sessions)
    {
        this.dashboard = dashboard;
        this.ledger = ledger;
        this.sessions = sessions;
        sessions.PlaybackStart += NativePlayback;
        timer = new Timer(Tick, null, 2000, 2000);
    }

    private void NativePlayback(object? sender, PlaybackProgressEventArgs e)
    {
        if (e.Session is { } s && !string.IsNullOrEmpty(s.DeviceId))
            ledger.NativePlayback(s.UserId, s.DeviceId);
    }

    private void Tick(object? state)
    {
        if (Interlocked.Exchange(ref running, 1) != 0) return;
        try
        {
            if (!Plugin.Tracking && last.Length == 0) { ledger.Reset(); return; }
            if (!Plugin.Tracking) ledger.Reset();
            var current = Plugin.Reporting ? ledger.Streams() : [];
            if (!current.SequenceEqual(last) || (current.Length > 0 && (rich != Plugin.RichCards || Environment.TickCount64 - refreshed >= 15000)))
            {
                rich = Plugin.RichCards;
                last = current;
                refreshed = Environment.TickCount64;
                SendData(true);
            }
        }
        catch (Exception) { /* Leave the stock listener running. */ }
        finally { Volatile.Write(ref running, 0); }
    }

    protected override async Task<IEnumerable<SessionInfoDto>> GetDataToSendForConnection(IWebSocketConnection connection)
    {
        var stock = await base.GetDataToSendForConnection(connection).ConfigureAwait(false);
        try
        {
            if (!Plugin.Reporting && !shown.TryGetValue(connection, out _)) return stock;
            if (connection.AuthorizationInfo is { IsApiKey: false, User: { } user } &&
                user.HasPermission(PermissionKind.IsAdministrator) && dashboard.IsAdmin(user.Id))
            {
                var previous = shown.GetOrCreateValue(connection);
                lock (previous) return dashboard.Project(stock.ToArray(), user.Id, previous);
            }
        }
        catch (Exception) { /* Never interrupt normal Sessions delivery. */ }
        return stock;
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        sessions.PlaybackStart -= NativePlayback;
        await timer.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsyncCore().ConfigureAwait(false);
    }
}
