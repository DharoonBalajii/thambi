using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Thambi.Core;
using Thambi.Core.Social;

namespace Thambi.Services.Social;

/// <summary>
/// Friends on the same Wi-Fi (a hostel, a classroom, a library), PC to PC, with no server and no
/// account. The Mac uses Apple's MultipeerConnectivity, which Windows does not have, so a Mac and
/// a PC do not see each other yet.
///
/// • Finding: a small "I'm here" packet (id, name, port) is broadcast on the local network every
///   few seconds while Study with friends is on. Nothing else is broadcast.
/// • Talking: TCP, encrypted from the first byte after a fresh P-256 key exchange, then AES-GCM
///   with a key per direction and a counter nonce. A frame that fails to decrypt ends the connection.
/// • Who is who: the first frame is the hello. For a new friend it carries the token both sides
///   will keep; after that, each connection proves the token with an HMAC over this connection's
///   own secret, so the token is never sent again and a recorded proof is worthless elsewhere.
/// </summary>
public sealed class LanTransport : IStudyTransport
{
    public const int DefaultDiscoveryPort = 47821;
    private const byte FrameData = 0, FrameHello = 1, FrameAccept = 2;
    private const int MaximumFrame = StudyWire.MaximumBytes + 64;
    private const int MaximumConnections = 64;
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan InvitationTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan AnnounceEvery = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LostAfter = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan FoundAgainAfter = TimeSpan.FromSeconds(10);

    private readonly IPAddress _listenAddress;
    private readonly int _discoveryPort;
    private readonly bool _discovery;
    private readonly IThambiLog _log;
    private readonly ConcurrentDictionary<Guid, Peer> _peers = new();
    private readonly ConcurrentDictionary<Guid, Connection> _connections = new();
    private readonly ConcurrentDictionary<Guid, Connection> _pending = new();
    /// <summary>Whose connection ended or never came about, and when. Soon after that their "I'm here" counts as new, so friends find each other again.</summary>
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _dropped = new();
    private StudyProfile? _profile;
    private TcpListener? _listener;
    private UdpClient? _udp;
    private CancellationTokenSource? _running;

    private sealed record Peer(string Name, IPEndPoint Endpoint, DateTimeOffset LastSeen);

    /// <param name="listenAddress">Any in the app; loopback in tests.</param>
    /// <param name="discovery">False in tests: peers are added with <see cref="AddPeer"/>.</param>
    public LanTransport(IPAddress? listenAddress = null, int discoveryPort = DefaultDiscoveryPort, bool discovery = true, IThambiLog? log = null)
    {
        _listenAddress = listenAddress ?? IPAddress.Any;
        _discoveryPort = discoveryPort;
        _discovery = discovery;
        _log = log ?? NullLog.Instance;
    }

    public event Action<TransportEvent>? Event;

    /// <summary>The TCP port this PC listens on while running.</summary>
    public int Port { get; private set; }

    public void Start(StudyProfile profile)
    {
        Stop();
        _profile = profile;
        _running = new CancellationTokenSource();
        _listener = new TcpListener(_listenAddress, 0);
        _listener.Start(16);
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptLoopAsync(_listener, _running.Token);
        if (_discovery) StartDiscovery(_running.Token);
    }

    public void Stop()
    {
        _running?.Cancel();
        _running?.Dispose();
        _running = null;
        try { _listener?.Stop(); } catch (SocketException) { }
        _listener = null;
        _udp?.Dispose();
        _udp = null;
        foreach (var connection in _connections.Values.Concat(_pending.Values)) connection.Close();
        _connections.Clear();
        _pending.Clear();
        _peers.Clear();
        _dropped.Clear();
    }

    public void Dispose() => Stop();

    /// <summary>For tests and a typed-in address: someone reachable at this endpoint.</summary>
    internal void AddPeer(Guid id, string name, IPEndPoint endpoint)
    {
        var isNew = !_peers.TryGetValue(id, out var known) || !known.Endpoint.Equals(endpoint);
        _peers[id] = new Peer(name, endpoint, DateTimeOffset.Now);
        if (isNew) Raise(new TransportEvent.Found(id, name));
    }

    public void Invite(Guid id, Func<byte[], byte[]?> helloForBinding)
    {
        if (_running is not { } running || !_peers.TryGetValue(id, out var peer) || _connections.ContainsKey(id) || _pending.ContainsKey(id)) return;
        _ = InviteAsync(id, peer.Endpoint, helloForBinding, running.Token);
    }

    public void AnswerInvitation(Guid id, bool accept)
    {
        if (!_pending.TryRemove(id, out var connection)) return;
        if (!accept || _connections.ContainsKey(id) || _connections.Count >= MaximumConnections)
        {
            connection.Close();
            return;
        }
        _ = AcceptInvitationAsync(id, connection);
    }

    public bool Send(Guid id, byte[] data)
    {
        if (!_connections.TryGetValue(id, out var connection) || data.Length > StudyWire.MaximumBytes) return false;
        _ = SendOrDropAsync(id, connection, FrameData, data);
        return true;
    }

    public void Disconnect(Guid id)
    {
        if (_connections.TryRemove(id, out var connection)) connection.Close();
        if (_pending.TryRemove(id, out var pending)) pending.Close();
    }

    public byte[]? ChannelBinding(Guid id) =>
        _connections.TryGetValue(id, out var connection) || _pending.TryGetValue(id, out connection) ? connection.Binding : null;

    // ---------------------------------------------------------------- connecting

    private async Task InviteAsync(Guid id, IPEndPoint endpoint, Func<byte[], byte[]?> helloForBinding, CancellationToken cancellationToken)
    {
        Connection? connection = null;
        TcpClient? client = null;
        try
        {
            client = new TcpClient(endpoint.AddressFamily);
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(HandshakeTimeout);
                await client.ConnectAsync(endpoint, timeout.Token).ConfigureAwait(false);
                connection = await Connection.HandshakeAsync(client, initiator: true, timeout.Token).ConfigureAwait(false);
            }
            if (helloForBinding(connection.Binding) is not { } hello || !_pending.TryAdd(id, connection)) { connection.Close(); return; }
            await connection.WriteAsync(FrameHello, hello, cancellationToken).ConfigureAwait(false);
            using (var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                wait.CancelAfter(InvitationTimeout);
                var (type, _) = await connection.ReadAsync(wait.Token).ConfigureAwait(false);
                if (type != FrameAccept) throw new IOException("not accepted");
            }
            _pending.TryRemove(KeyValuePair.Create(id, connection));
            Opened(id, connection, cancellationToken);
        }
        catch (Exception error) when (error is IOException or SocketException or OperationCanceledException or CryptographicException or InvalidDataException or ObjectDisposedException)
        {
            // Only this one: they may be asking from their side at the same time.
            if (connection is not null) _pending.TryRemove(KeyValuePair.Create(id, connection));
            connection?.Close();
            client?.Dispose();
            RaiseDisconnected(id);
        }
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false); }
            // Someone hung up before they were let in. That says nothing about the next one.
            catch (SocketException) when (!cancellationToken.IsCancellationRequested)
            {
                if (!await PauseAsync(cancellationToken).ConfigureAwait(false)) return;
                continue;
            }
            catch (Exception error) when (error is SocketException or OperationCanceledException or ObjectDisposedException or InvalidOperationException) { return; }
            if (_connections.Count + _pending.Count >= MaximumConnections) { client.Dispose(); continue; }
            _ = IncomingAsync(client, cancellationToken);
        }
    }

    /// <summary>A short wait after a network error, so a loop doesn't spin. False when it was stopped meanwhile.</summary>
    private static async Task<bool> PauseAsync(CancellationToken cancellationToken)
    {
        try { await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { return false; }
        return true;
    }

    private async Task IncomingAsync(TcpClient client, CancellationToken cancellationToken)
    {
        Connection? connection = null;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(HandshakeTimeout);
            connection = await Connection.HandshakeAsync(client, initiator: false, timeout.Token).ConfigureAwait(false);
            var (type, hello) = await connection.ReadAsync(timeout.Token).ConfigureAwait(false);
            if (type != FrameHello || StudyWire.Decoded(hello) is not StudyWire.Hello { Profile.Id: var id } || id == _profile?.Id
                || _connections.ContainsKey(id) || !_pending.TryAdd(id, connection))
            {
                connection.Close();
                return;
            }
            Raise(new TransportEvent.Invited(id, hello));
            // An invitation nobody answers is dropped.
            Connection waiting = connection;
            _ = Task.Delay(InvitationTimeout, cancellationToken).ContinueWith(_task =>
            {
                if (!_pending.TryRemove(KeyValuePair.Create(id, waiting))) return;
                waiting.Close();
                RaiseDisconnected(id);
            }, TaskScheduler.Default);
        }
        catch (Exception error) when (error is IOException or SocketException or OperationCanceledException or CryptographicException or InvalidDataException or ObjectDisposedException)
        {
            connection?.Close();
            client.Dispose();
        }
    }

    private async Task AcceptInvitationAsync(Guid id, Connection connection)
    {
        try
        {
            await connection.WriteAsync(FrameAccept, [], CancellationToken.None).ConfigureAwait(false);
            Opened(id, connection, _running?.Token ?? CancellationToken.None);
        }
        catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException)
        {
            connection.Close();
        }
    }

    private void Opened(Guid id, Connection connection, CancellationToken cancellationToken)
    {
        if (!_connections.TryAdd(id, connection)) { connection.Close(); return; }
        Raise(new TransportEvent.Connected(id));
        _ = ReadLoopAsync(id, connection, cancellationToken);
    }

    private async Task ReadLoopAsync(Guid id, Connection connection, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var (type, data) = await connection.ReadAsync(cancellationToken).ConfigureAwait(false);
                if (type == FrameData) Raise(new TransportEvent.Received(id, data));
            }
        }
        catch (Exception error) when (error is IOException or SocketException or OperationCanceledException or CryptographicException or InvalidDataException or ObjectDisposedException) { }
        finally
        {
            connection.Close();
            if (_connections.TryGetValue(id, out var current) && current == connection && _connections.TryRemove(id, out _))
                RaiseDisconnected(id);
        }
    }

    private async Task SendOrDropAsync(Guid id, Connection connection, byte type, byte[] data)
    {
        try { await connection.WriteAsync(type, data, CancellationToken.None).ConfigureAwait(false); }
        catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException) { connection.Close(); } // the loop that reads from it tells the others
    }

    private void RaiseDisconnected(Guid id)
    {
        _dropped[id] = DateTimeOffset.Now;
        Raise(new TransportEvent.Disconnected(id));
    }

    private void Raise(TransportEvent transportEvent)
    {
        try { Event?.Invoke(transportEvent); }
        catch (Exception error) { _log.Warn($"Friends event failed: {error.GetType().Name}"); }
    }

    // ---------------------------------------------------------------- finding people

    private void StartDiscovery(CancellationToken cancellationToken)
    {
        try
        {
            var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, _discoveryPort));
            _udp = udp;
            _ = AnnounceLoopAsync(udp, cancellationToken);
            _ = ListenLoopAsync(udp, cancellationToken);
        }
        catch (SocketException error)
        {
            _log.Warn($"Friends: could not look for people nearby ({error.SocketErrorCode})");
        }
    }

    private async Task AnnounceLoopAsync(UdpClient udp, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && _profile is { } profile)
        {
            var packet = Encoding.UTF8.GetBytes(new JsonObject { ["v"] = 1, ["id"] = profile.Id.ToString("D"), ["name"] = profile.Name, ["port"] = Port }.ToJsonString());
            try { await udp.SendAsync(packet, new IPEndPoint(IPAddress.Broadcast, _discoveryPort), cancellationToken).ConfigureAwait(false); }
            catch (Exception error) when (error is SocketException or ObjectDisposedException) { }
            foreach (var (id, peer) in _peers)
                if (DateTimeOffset.Now - peer.LastSeen > LostAfter && _peers.TryRemove(id, out _))
                {
                    _dropped.TryRemove(id, out _);
                    Raise(new TransportEvent.Lost(id));
                }
            try { await Task.Delay(AnnounceEvery, cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task ListenLoopAsync(UdpClient udp, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            UdpReceiveResult result;
            try { result = await udp.ReceiveAsync(cancellationToken).ConfigureAwait(false); }
            // Windows reports here that an earlier packet did not arrive. The next one can still be received.
            catch (SocketException) when (!cancellationToken.IsCancellationRequested)
            {
                if (!await PauseAsync(cancellationToken).ConfigureAwait(false)) return;
                continue;
            }
            catch (Exception error) when (error is SocketException or OperationCanceledException or ObjectDisposedException) { return; }
            if (ParseAnnouncement(result.Buffer) is not { } announcement || announcement.Id == _profile?.Id) continue;
            var endpoint = new IPEndPoint(result.RemoteEndPoint.Address, announcement.Port);
            // Someone new, or back on a new port after a restart.
            var isNew = !_peers.TryGetValue(announcement.Id, out var known) || !known.Endpoint.Equals(endpoint);
            // A room never holds this many real people; a PC pretending to be hundreds is ignored.
            if (known is null && _peers.Count >= 60) continue;
            _peers[announcement.Id] = new Peer(announcement.Name, endpoint, DateTimeOffset.Now);
            var isBack = _dropped.TryGetValue(announcement.Id, out var since) && DateTimeOffset.Now - since > FoundAgainAfter && _dropped.TryRemove(announcement.Id, out _);
            if (isNew || isBack) Raise(new TransportEvent.Found(announcement.Id, announcement.Name));
        }
    }

    internal static (Guid Id, string Name, int Port)? ParseAnnouncement(byte[] packet)
    {
        if (packet.Length > 512) return null;
        try
        {
            var node = JsonNode.Parse(packet);
            if (node?["v"]?.GetValue<int>() != 1 || !Guid.TryParse(node["id"]?.GetValue<string>(), out var id)) return null;
            var port = node["port"]?.GetValue<int>() ?? 0;
            if (port is < 1 or > 65535) return null;
            return (id, StudySocial.CleanedName(node["name"]?.GetValue<string>() ?? ""), port);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    // ---------------------------------------------------------------- one encrypted connection

    internal sealed class Connection
    {
        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private readonly AesGcm _sendKey;
        private readonly AesGcm _receiveKey;
        private readonly SemaphoreSlim _writeGate = new(1, 1);
        private ulong _sendCounter;
        private ulong _receiveCounter;
        private int _closed;

        public byte[] Binding { get; }

        private Connection(TcpClient client, byte[] sendKey, byte[] receiveKey, byte[] binding)
        {
            _client = client;
            _stream = client.GetStream();
            _sendKey = new AesGcm(sendKey, 16);
            _receiveKey = new AesGcm(receiveKey, 16);
            Binding = binding;
        }

        public static async Task<Connection> HandshakeAsync(TcpClient client, bool initiator, CancellationToken cancellationToken)
        {
            var stream = client.GetStream();
            using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            var mine = ecdh.PublicKey.ExportSubjectPublicKeyInfo();
            var header = new byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(header, (ushort)mine.Length);
            await stream.WriteAsync(header.Concat(mine).ToArray(), cancellationToken).ConfigureAwait(false);

            await stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
            var length = BinaryPrimitives.ReadUInt16BigEndian(header);
            if (length is < 32 or > 200) throw new InvalidDataException("key length");
            var theirs = new byte[length];
            await stream.ReadExactlyAsync(theirs, cancellationToken).ConfigureAwait(false);
            using var other = ECDiffieHellman.Create();
            other.ImportSubjectPublicKeyInfo(theirs, out _);
            if (other.KeySize != 256) throw new InvalidDataException("curve");

            var secret = ecdh.DeriveRawSecretAgreement(other.PublicKey);
            var (first, second) = initiator ? (mine, theirs) : (theirs, mine);
            var transcript = SHA256.HashData([.. first, .. second]);
            var keys = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 96, transcript, "thambi friends v1"u8.ToArray());
            CryptographicOperations.ZeroMemory(secret);
            var toResponder = keys[..32];
            var toInitiator = keys[32..64];
            var binding = keys[64..];
            CryptographicOperations.ZeroMemory(keys);
            return initiator
                ? new Connection(client, toResponder, toInitiator, binding)
                : new Connection(client, toInitiator, toResponder, binding);
        }

        public async Task WriteAsync(byte type, byte[] data, CancellationToken cancellationToken)
        {
            await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var plain = new byte[data.Length + 1];
                plain[0] = type;
                data.CopyTo(plain, 1);
                var frame = new byte[4 + plain.Length + 16];
                BinaryPrimitives.WriteInt32BigEndian(frame, plain.Length + 16);
                _sendKey.Encrypt(Nonce(_sendCounter++), plain, frame.AsSpan(4, plain.Length), frame.AsSpan(4 + plain.Length, 16));
                await _stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
            }
            finally { _writeGate.Release(); }
        }

        /// <summary>One frame. Throws on a bad length or a frame that does not decrypt, which ends the connection.</summary>
        public async Task<(byte Type, byte[] Data)> ReadAsync(CancellationToken cancellationToken)
        {
            var header = new byte[4];
            await _stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
            var length = BinaryPrimitives.ReadInt32BigEndian(header);
            if (length < 17 || length > MaximumFrame) throw new InvalidDataException("frame length");
            var frame = new byte[length];
            await _stream.ReadExactlyAsync(frame, cancellationToken).ConfigureAwait(false);
            var plain = new byte[length - 16];
            _receiveKey.Decrypt(Nonce(_receiveCounter++), frame.AsSpan(0, plain.Length), frame.AsSpan(plain.Length), plain);
            return (plain[0], plain[1..]);
        }

        private static byte[] Nonce(ulong counter)
        {
            var nonce = new byte[12];
            BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(4), counter);
            return nonce;
        }

        public void Close()
        {
            if (Interlocked.Exchange(ref _closed, 1) == 1) return;
            _client.Dispose();
            _sendKey.Dispose();
            _receiveKey.Dispose();
        }
    }
}
