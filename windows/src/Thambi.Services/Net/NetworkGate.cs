using System.Net;
using System.Net.WebSockets;
using Thambi.Core;
using Thambi.Core.Cloud;
using Thambi.Core.Privacy;
using Thambi.Services.Storage;

namespace Thambi.Services.Net;

/// <summary>The door said no, so nothing was sent. To every caller this is a server that could not
/// be reached; the message is a fixed sentence for the student.</summary>
public sealed class NetworkRefusedException(NetworkDoor.Refusal refusal) : HttpRequestException(NetworkDoor.Sentence(refusal)), IUserFacingError
{
    public NetworkDoor.Refusal Refusal { get; } = refusal;
    public string UserMessage => Message;
}

/// <summary>How long one caller waits, and how it keeps its connections. Each keeps what suits it.</summary>
public sealed record NetworkLimits(TimeSpan Timeout)
{
    /// <summary>For opening the connection alone. Null: only <see cref="Timeout"/> counts.</summary>
    public TimeSpan? Connect { get; init; }
    /// <summary>How long an open connection is used again. Null: as long as it stays open.</summary>
    public TimeSpan? KeepConnection { get; init; }
    /// <summary>How often a request may be sent on to another address. Each one is checked first.</summary>
    public int Redirects { get; init; }

    /// <summary>For Thambi Cloud: a connection is reused for ten minutes (the Mac saw handshake
    /// failures on cold large uploads), and opening one may take 20 seconds.</summary>
    public static NetworkLimits Cloud(TimeSpan timeout) =>
        new(timeout) { Connect = TimeSpan.FromSeconds(20), KeepConnection = TimeSpan.FromMinutes(10) };
}

/// <summary>
/// The one door every connection goes through (NetworkGate.swift on the Mac). It is the only file
/// that makes an HttpClient or a web socket: each caller asks for a client for one purpose and keeps
/// its own time-outs, streaming and cancelling, and the door checks every request and every redirect
/// against <see cref="NetworkDoor"/> first. A refused request is never sent. No cookies are kept.
/// Until the student has agreed to the privacy policy the door is shut for every purpose.
///
/// It tells <see cref="NetworkUseLog"/> one thing: that a purpose was used now.
/// </summary>
public sealed class NetworkGate
{
    private readonly Func<NetworkDoor.Switches> _switches;
    private readonly Func<NetworkDoor.Places> _places;
    private readonly Action<NetworkDoor.Purpose> _used;
    private readonly Func<bool> _hasAgreed;

    /// <param name="switches">Asked before every request, so a switch works from the next request on.</param>
    /// <param name="used">Called for each request that goes, before it does.</param>
    /// <param name="hasAgreed">Whether the privacy policy was agreed to, asked each time. Null: tests that are about something else.</param>
    public NetworkGate(Func<NetworkDoor.Switches> switches, Func<NetworkDoor.Places> places, Action<NetworkDoor.Purpose>? used = null, Func<bool>? hasAgreed = null)
    {
        _hasAgreed = hasAgreed ?? (() => true);
        _switches = switches;
        _places = places;
        _used = used ?? (_ => { });
    }

    /// <summary>The app's door: it goes by the saved settings.</summary>
    public static NetworkGate ForApp(SettingsStore settings, NetworkUseLog uses) =>
        new(() => SwitchesIn(settings.Current), () => PlacesIn(settings.Current), uses.Mark, () => ThambiPrivacy.HasAccepted(settings.Current.AcceptedLegalVersion));

    internal static NetworkDoor.Switches SwitchesIn(ThambiSettings settings) => new()
    {
        HearsOnDevice = settings.QuestionSpeechOnDevice,
        OnlineFriends = settings.OnlineFriendsEnabled,
        WifiFriends = settings.FriendsEnabled,
        CrashReports = settings.CrashReportsEnabled,
        PhoneSync = settings.PhoneSyncEnabled,
        PrivateMode = PrivateMode.Read(settings.PrivateModeText).State.IsOn,
    };

    /// <summary>Thambi Cloud's address, from the one place that knows it. Sentry's is left out: only
    /// its own library goes there, never this door.</summary>
    internal static NetworkDoor.Places PlacesIn(ThambiSettings settings)
    {
        var cloud = new List<NetworkDoor.Address>();
        if (NetworkDoor.AddressOf(ThambiCloud.MessagesUri(ThambiCloud.ServerInUse(settings.CloudServer))) is { } address) cloud.Add(address);
        return new NetworkDoor.Places(cloud);
    }

    /// <summary>Whether the student has agreed to the privacy policy in use now. Before that nothing may start.</summary>
    public bool HasAgreed => _hasAgreed();

    /// <summary>For what the door does not carry itself (<see cref="NetworkDoor.KnownExceptions"/>): whether it may start.</summary>
    public bool IsOpen(NetworkDoor.Purpose purpose, NetworkDoor.Use use = NetworkDoor.Use.Normal) => HasAgreed && NetworkDoor.IsOpen(purpose, use, _switches());

    /// <summary>The same: it is being used now.</summary>
    public void Used(NetworkDoor.Purpose purpose) => _used(purpose);

    /// <summary>Throws <see cref="NetworkRefusedException"/> when this purpose may not reach this address now.</summary>
    public void Check(NetworkDoor.Purpose purpose, NetworkDoor.Use use, Uri? uri)
    {
        var refusal = NetworkDoor.RefusalFor(purpose, use, uri, _switches(), _places());
        if (refusal != NetworkDoor.Refusal.WrongAddress && !HasAgreed) refusal = NetworkDoor.Refusal.NotAgreed;
        if (refusal is { } reason) throw new NetworkRefusedException(reason);
    }

    // ---- Requests ----

    /// <summary>
    /// An HttpClient for one purpose. A caller that was given no gate gets a client that refuses
    /// everything, so a forgotten gate can never be a way around it.
    /// </summary>
    /// <param name="handler">Tests put their own server here. Without a gate it is asked directly;
    /// with one, the door checks first. The app passes null.</param>
    public static HttpClient Client(NetworkGate? gate, NetworkDoor.Purpose purpose, NetworkLimits limits,
        NetworkDoor.Use use = NetworkDoor.Use.Normal, HttpMessageHandler? handler = null)
    {
        // A test's own handler can be used for several calls, so it is never disposed here.
        if (gate is null && handler is not null) return new HttpClient(handler, disposeHandler: false) { Timeout = limits.Timeout };
        var door = new Door(gate, purpose, use, limits.Redirects) { InnerHandler = handler ?? Connections(limits) };
        return new HttpClient(door, disposeHandler: handler is null) { Timeout = limits.Timeout };
    }

    /// <summary>The real network. It follows no redirect by itself: the door does, after checking it.</summary>
    private static SocketsHttpHandler Connections(NetworkLimits limits)
    {
        var connections = new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false };
        if (limits.Connect is { } connect) connections.ConnectTimeout = connect;
        if (limits.KeepConnection is { } keep) connections.PooledConnectionLifetime = keep;
        return connections;
    }

    private static readonly HttpRequestOptionsKey<bool> CarriesNothing = new("thambi.carries-nothing");

    /// <summary>Marks a request that carries nothing of the student's, such as fetching a speech pass
    /// ahead of time: "Last used" would name a moment when nothing was said.</summary>
    public static HttpRequestMessage NotCounted(HttpRequestMessage request)
    {
        request.Options.Set(CarriesNothing, true);
        return request;
    }

    private sealed class Door(NetworkGate? gate, NetworkDoor.Purpose purpose, NetworkDoor.Use use, int redirects) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var open = Pass(request);
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            for (var i = 0; i < redirects && Next(open, request, response) is { } next; i++)
            {
                response.Dispose();
                request.RequestUri = next;
                response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            }
            return response;
        }

        /// <summary>Nobody in Thambi waits for a request on its own thread, but the way must not be open.</summary>
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Pass(request);
            return base.Send(request, cancellationToken);
        }

        private NetworkGate Pass(HttpRequestMessage request)
        {
            if (gate is null) throw new NetworkRefusedException(NetworkDoor.Refusal.WrongAddress);
            gate.Check(purpose, use, request.RequestUri);
            if (!request.Options.TryGetValue(CarriesNothing, out var isEmpty) || !isEmpty) gate.Used(purpose);
            return gate;
        }

        /// <summary>
        /// Where a "moved" answer sends the request on to, when the rule lets it go there. Otherwise
        /// null, and the caller gets the answer itself, which every caller already treats as a
        /// failure. Only for plain fetches: what a request carries is never sent a second time.
        /// </summary>
        private Uri? Next(NetworkGate open, HttpRequestMessage request, HttpResponseMessage response)
        {
            if (request.Method != HttpMethod.Get || request.RequestUri is not { } from) return null;
            if (response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)) return null;
            if (response.Headers.Location is not { } location) return null;
            var to = location;
            if (!location.IsAbsoluteUri && !Uri.TryCreate(from, location, out to)) return null;
            var refusal = NetworkDoor.RedirectRefusal(purpose, use, from, to, request.Headers.Contains("Authorization"), open._switches(), open._places());
            return refusal is null ? to : null;
        }
    }

    // ---- Web sockets ----

    /// <summary>As .NET sets it up for a web socket by itself, except that it follows no redirect:
    /// the address was checked, and another one would not be.</summary>
    private static readonly HttpMessageInvoker SocketConnections = new(new SocketsHttpHandler
    {
        UseCookies = false,
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.Zero,
    });

    /// <summary>Opens a web socket, or throws and leaves nothing open.</summary>
    public async Task<ClientWebSocket> OpenWebSocketAsync(NetworkDoor.Purpose purpose, Uri uri, CancellationToken cancellationToken)
    {
        Check(purpose, NetworkDoor.Use.Normal, uri);
        Used(purpose);
        var socket = new ClientWebSocket();
        try
        {
            await socket.ConnectAsync(uri, SocketConnections, cancellationToken).ConfigureAwait(false);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
