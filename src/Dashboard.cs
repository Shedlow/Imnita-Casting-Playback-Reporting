using Jellyfin.Api.Controllers;
using Jellyfin.Api.WebSocketListeners;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Logging;

namespace Imnita.CastingPlaybackReporting;

public sealed class Dashboard(CastLedger ledger, IUserManager users, ILibraryManager library)
{
    public bool IsAdmin(Guid id) => users.GetUserById(id)?.HasPermission(PermissionKind.IsAdministrator) == true;

    public SessionInfoDto[] Project(SessionInfoDto[] input, Dictionary<string, SessionInfoDto>? previous = null)
    {
        var candidates = Plugin.Reporting ? ledger.Snapshot() : [];
        if (candidates.Length == 0 && previous is not { Count: > 0 }) return input;
        var output = input.ToList();
        var now = DateTime.UtcNow;
        var active = new HashSet<string>();
        foreach (var candidate in candidates)
        {
            var matches = input.Where(s => s.DeviceId == candidate.Device).ToArray();
            if (matches.Length != 1) continue;
            var session = matches[0];
            if (session.Id != candidate.Session || session.UserId != candidate.User ||
                !Negotiation.Moonfin(session.Client) || session.NowPlayingItem != null ||
                input.Any(s => s.UserId == candidate.User && s.NowPlayingItem?.Id == candidate.Item)) continue;
            var user = users.GetUserById(candidate.User);
            if (user == null || user.HasPermission(PermissionKind.IsDisabled)) continue;
            var item = library.GetItemById<Video>(candidate.Item, user);
            if (item == null || item.GetPlayAccess(user) != PlayAccess.Full) continue;
            var title = item is Episode ep && ep.SeriesName != null && ep.ParentIndexNumber.HasValue && ep.IndexNumber.HasValue
                ? $"{ep.SeriesName} S{ep.ParentIndexNumber:00}E{ep.IndexNumber:00}" : item.Name;
            var copy = Copy(session, now);
            copy.DeviceName = $"{session.DeviceName} • Cast inferred • {title}";
            output[Array.IndexOf(input, session)] = copy;
            active.Add(candidate.Device);
            if (previous != null)
                previous[candidate.Device] = new SessionInfoDto { Id = session.Id, DeviceId = session.DeviceId,
                    DeviceName = session.DeviceName, Client = session.Client, ApplicationVersion = session.ApplicationVersion,
                    UserId = session.UserId, UserName = session.UserName };
        }

        // Jellyfin Web merges by device. Omission alone leaves an inferred label cached.
        if (previous != null)
        {
            foreach (var device in previous.Keys.Except(active).ToArray())
            {
                var index = Array.FindIndex(input, s => s.DeviceId == device);
                if (index < 0) output.Add(Copy(previous[device], now));
                else if (input[index].NowPlayingItem == null) output[index] = Copy(input[index], now);
                previous.Remove(device);
            }
        }
        return output.ToArray();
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
                ok.Value = dashboard.Project(data.ToArray());
        }
        catch (Exception) { /* Keep the stock authorized result. */ }
        await next();
    }
}

public sealed class CastSessions : SessionInfoWebSocketListener
{
    private readonly Dashboard dashboard;
    private readonly CastLedger ledger;
    private readonly Timer timer;
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IWebSocketConnection, Dictionary<string, SessionInfoDto>> shown = new();
    private Sender[] last = [];
    private long refreshed;
    private int running;

    public CastSessions(ILogger<SessionInfoWebSocketListener> logger, ISessionManager sessions, Dashboard dashboard,
        CastLedger ledger) : base(logger, sessions)
    {
        this.dashboard = dashboard;
        this.ledger = ledger;
        timer = new Timer(Tick, null, 2000, 2000);
    }

    private void Tick(object? state)
    {
        if (Interlocked.Exchange(ref running, 1) != 0) return;
        try
        {
            if (!Plugin.Tracking && last.Length == 0) { ledger.Reset(); return; }
            if (!Plugin.Tracking) ledger.Reset();
            var current = Plugin.Reporting ? ledger.Snapshot() : [];
            if (!current.SequenceEqual(last) || (current.Length > 0 && Environment.TickCount64 - refreshed >= 30000))
            {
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
                lock (previous) return dashboard.Project(stock.ToArray(), previous);
            }
        }
        catch (Exception) { /* Never interrupt normal Sessions delivery. */ }
        return stock;
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        await timer.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsyncCore().ConfigureAwait(false);
    }
}
