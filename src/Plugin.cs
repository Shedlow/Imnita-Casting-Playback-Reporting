using Jellyfin.Api.WebSocketListeners;
using MediaBrowser.Controller.Net;
using MediaBrowser.Common.Api;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Imnita.CastingPlaybackReporting;

public sealed class Preferences : BasePluginConfiguration
{
    public bool DashboardLabels { get; set; }
    public bool RichCards { get; set; }
    public int CastMode { get; set; }
    [System.Xml.Serialization.XmlIgnore]
    public bool IntegrationAvailable => Plugin.Supported && !Plugin.Conflict;
    public int Schema { get; set; } = 1;
    public int Minutes { get; set; } = 5;
}

public sealed class Plugin : BasePlugin<Preferences>, IHasWebPages
{
    public const string Title = "Imnita Casting Playback Reporting";
    public override string Name => Title;
    public override Guid Id => new("01a2a091-9cb7-7c55-93d4-e8a71b12e0c9");
    internal static Plugin? Current;
    internal static bool Supported;
    internal static bool Reporting => Supported && !Conflict && Current?.Configuration is { Schema: 1, DashboardLabels: true };
    internal static bool RichCards => Reporting && Current?.Configuration.RichCards == true;
    internal static int Mode => Supported && !Conflict && Current?.Configuration is { Schema: 1 } c ? c.CastMode : 0;
    internal static bool Tracking => Reporting || Mode is 1 or 2 or 4;
    internal static bool Conflict => AppDomain.CurrentDomain.GetData(typeof(Plugin).FullName!) is not 1;

    public Plugin(IApplicationPaths paths, IXmlSerializer xml, ILogger<Plugin> log) : base(paths, xml)
    {
        Current = this;
        log.LogInformation("{Name} {Version} loaded. Dashboard integration supported: {Supported}", Title, Version, Supported);
        if (Conflict)
            log.LogError("{Name} registration conflict. Disable extra copies offline and restart Jellyfin.", Title);
    }

    public override void UpdateConfiguration(BasePluginConfiguration configuration)
    {
        if (Conflict || Configuration.Schema != 1 || configuration is not Preferences { Schema: 1, CastMode: >= 0 and <= 4, Minutes: >= 1 and <= 15 })
            throw new InvalidOperationException("Check plugin copies, schema and duration (1–15 minutes).");
        var previous = Configuration;
        try { base.UpdateConfiguration(configuration); }
        catch { Configuration = previous; throw; }
    }

    public IEnumerable<PluginPageInfo> GetPages()
    {
        yield return new() { Name = "ImnitaCastingPlaybackReporting",
            EmbeddedResourcePath = "Imnita.CastingPlaybackReporting.settings.html" };
    }
}

public sealed class Registration : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection services, IServerApplicationHost host)
    {
        var domain = AppDomain.CurrentDomain;
        lock (domain)
        {
            var key = typeof(Plugin).FullName!;
            var duplicate = domain.GetData(key) != null ||
                services.Any(s => s.ServiceType.FullName == typeof(Capture).FullName);
            domain.SetData(key, duplicate ? 2 : 1);
            if (duplicate) return;
            services.AddSingleton(new Capture(TimeProvider.System));
            services.AddSingleton(new CastLedger(TimeProvider.System));
            services.Configure<MvcOptions>(o => o.Filters.Add<Observer>());
            if (host.ApplicationVersion.Major != 12 || host.ApplicationVersion.Minor != 4) return;
            var slots = services.Where(s => s.ServiceType == typeof(IWebSocketListener) && !s.IsKeyedService &&
                s.ImplementationType == typeof(SessionInfoWebSocketListener) && s.Lifetime == ServiceLifetime.Singleton).ToArray();
            if (slots.Length != 1) return;
            services.AddSingleton<Dashboard>();
            services[services.IndexOf(slots[0])] = ServiceDescriptor.Singleton<IWebSocketListener, CastSessions>();
            services.Configure<MvcOptions>(o => { o.Filters.Add<Negotiation>(); o.Filters.Add<SessionResults>(); });
            Plugin.Supported = true;
        }
    }
}

[ApiController, Route("ImnitaCasting"), Authorize(Policy = Policies.RequiresElevation)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CaptureController(Capture capture) : ControllerBase
{
    [HttpGet]
    public IActionResult Status() => Execute("status", "");

    [HttpPost("{operation}/{label}")]
    public IActionResult Command(string operation, string label) => Execute(operation, label);

    private IActionResult Execute(string operation, string label)
    {
        if (!Observer.UserId(User, out _)) return Forbid();
        if (Plugin.Conflict || Plugin.Current?.Configuration.Schema != 1)
            return Conflict("Check for duplicate installations or incompatible settings.");
        var result = capture.Command(operation, label, Plugin.Current.Configuration.Minutes);
        return result is null ? BadRequest() : Ok(result);
    }
}

// Server administrators and server API keys only. Follows the "Show inferred casts" switch.
[ApiController, Route("ImnitaCasting"), Authorize(Policy = Policies.RequiresElevation)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ActiveCastsController(IServiceProvider services) : ControllerBase
{
    [HttpGet("Active")]
    public IActionResult Active()
    {
        var dashboard = Plugin.Reporting ? services.GetService<Dashboard>() : null;
        return Ok(new { Version = 1, Enabled = dashboard != null, Casts = dashboard?.Active(Observer.UserId(User, out var viewer) ? viewer : null) ?? [] });
    }
}
