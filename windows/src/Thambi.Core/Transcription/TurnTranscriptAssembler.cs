using System.Text;
using System.Text.Json;

namespace Thambi.Core.Transcription;

/// <summary>
/// The pure half of the Mac's AssemblyAIStreamingTranscriptionProvider: builds the websocket URL
/// and assembles "Turn" messages into one transcript. A turn arrives many times as it grows; the
/// formatted copy (punctuation, capitals) replaces the raw one; finished turns are kept in order;
/// the turn still being spoken is appended at the end.
/// </summary>
public sealed class TurnTranscriptAssembler
{
    public const string TokenUrl = "https://streaming.assemblyai.com/v3/token?expires_in_seconds=480";
    public const string WebsocketBaseUrl = "wss://streaming.assemblyai.com/v3/ws";
    public const string SpeechModel = "u3-rt-pro";

    private readonly SortedDictionary<int, (string Text, bool IsFormatted)> _finishedTurns = new();
    private int? _activeTurnOrder;
    private string _activeTurnText = "";

    /// <summary>The websocket URL for a session. The key never goes in it, only a short-lived token.</summary>
    public static Uri WebsocketUri(string temporaryToken, IEnumerable<string> keyterms)
    {
        var query = new StringBuilder();
        void Add(string name, string value)
        {
            query.Append(query.Length == 0 ? '?' : '&').Append(Uri.EscapeDataString(name)).Append('=').Append(Uri.EscapeDataString(value));
        }
        Add("sample_rate", "16000");
        Add("encoding", "pcm_s16le");
        Add("format_turns", "true");
        Add("speech_model", SpeechModel);
        var terms = keyterms.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToArray();
        if (terms.Length > 0) Add("keyterms_prompt", JsonSerializer.Serialize(terms));
        Add("token", temporaryToken);
        return new Uri(WebsocketBaseUrl + query);
    }

    /// <summary>True when the last turn message fed was a finished (or formatted) turn.</summary>
    public bool LastMessageEndedTurn { get; private set; }

    /// <summary>Feeds one message from the socket. Returns true when it was a turn.</summary>
    public bool Feed(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!root.TryGetProperty("type", out var type) || type.GetString() != "Turn") return false;
            var transcript = root.TryGetProperty("transcript", out var t) ? (t.GetString() ?? "").Trim() : "";
            int? order = root.TryGetProperty("turn_order", out var o) && o.TryGetInt32(out var value) ? value : null;
            var endOfTurn = root.TryGetProperty("end_of_turn", out var e) && e.ValueKind == JsonValueKind.True;
            var isFormatted = root.TryGetProperty("turn_is_formatted", out var f) && f.ValueKind == JsonValueKind.True;
            var turnOrder = order ?? _activeTurnOrder ?? ((_finishedTurns.Count == 0 ? -1 : _finishedTurns.Keys.Max()) + 1);
            LastMessageEndedTurn = endOfTurn || isFormatted;

            if (endOfTurn || isFormatted)
            {
                if (_activeTurnOrder == turnOrder)
                {
                    _activeTurnOrder = null;
                    _activeTurnText = "";
                }
                Store(turnOrder, transcript, isFormatted);
            }
            else
            {
                _activeTurnOrder = turnOrder;
                _activeTurnText = transcript;
            }
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private void Store(int turnOrder, string text, bool isFormatted)
    {
        if (text.Length == 0) return;
        // A formatted copy is never replaced by a raw one.
        if (_finishedTurns.TryGetValue(turnOrder, out var existing) && existing.IsFormatted && !isFormatted) return;
        _finishedTurns[turnOrder] = (text, isFormatted);
    }

    /// <summary>Everything heard so far, finished turns in order, then the one still being spoken.</summary>
    public string Transcript
    {
        get
        {
            var parts = _finishedTurns.Values.Select(v => v.Text).Where(v => v.Length > 0).ToList();
            if (_activeTurnText.Trim().Length > 0) parts.Add(_activeTurnText.Trim());
            return string.Join(" ", parts);
        }
    }

    /// <summary>The message that asks the server to finish the current turn now (the keys were let go).</summary>
    public const string ForceEndpointMessage = "{\"type\":\"ForceEndpoint\"}";
    public const string TerminateMessage = "{\"type\":\"Terminate\"}";
}
