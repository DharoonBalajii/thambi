using System.Diagnostics;
using Thambi.Services.Speech;

var root = Path.GetFullPath(args[0]);
var lite = args.Contains("--lite");
await LiveModels.EnsureAsync(root, !lite, _ => { }, default);
var clock = Stopwatch.StartNew();
var moon = args.FirstOrDefault(arg => arg.StartsWith("--moon="))?[7..];
using var finalizer = moon == null ? null : new Thambi.Services.Transcription.MoonshineTranscriber(() => Path.Combine(moon, LocalModels.Moonshine.FolderName));
finalizer?.WarmUp();
using var ears = new LiveSpeech(root, finalizer);
using var voice = lite ? null : new KokoroVoice(root);
using var windows = lite ? new Windows.Media.SpeechSynthesis.SpeechSynthesizer() : null;
async Task<(float[] Samples, int Rate)> Generate(string phrase)
{
    if (voice != null) return voice.Generate(phrase, default);
    using var wav = await windows!.SynthesizeTextToStreamAsync(phrase);
    using var reader = new NAudio.Wave.WaveFileReader(wav.AsStreamForRead());
    var samples = new float[reader.SampleCount];
    for (int i = 0; i < samples.Length; i++) samples[i] = reader.ReadNextSampleFrame()[0];
    return (samples, reader.WaveFormat.SampleRate);
}
Console.WriteLine($"Load {clock.Elapsed.TotalMilliseconds:F1} ms");
var frame = 0;
var detected = -1;
var endpoint = -1;
double tail = 0;
var text = "";
var events = 0;
var partials = 0;
ears.Started += () => detected = frame;
ears.Partial += value => { if (value.Length > 0) partials++; };
ears.Final += (value, elapsed) => { events++; text += " " + value; endpoint = frame; tail += elapsed; };
for (var i = 0; i < 100; i++) ears.Accept(new float[512]);
if (events != 0 || detected >= 0) throw new InvalidOperationException("Silence triggered speech.");
string[] phrases = ["Ready to begin.", "What is the speed of light", "Explain photosynthesis", "Tell me about gravity",
    "How do I calculate the area of a circle", "What is the capital of India", "Show me the next step",
    "Explain the water cycle", "How does a battery work", "Can you give me an example", "Please stop talking"];
Console.WriteLine("tts_ms,seconds,decode_ms,onset_ms,end_ms,final_ms,partials,events,expected,heard");
foreach (var phrase in phrases)
{
    ears.Reset();
    events = partials = 0;
    detected = endpoint = -1;
    text = "";
    tail = 0;
    clock.Restart();
    var (samples, rate) = await Generate(phrase);
    var tts = clock.Elapsed.TotalMilliseconds;
    var first = Array.FindIndex(samples, x => Math.Abs(x) > .01f);
    var last = Array.FindLastIndex(samples, x => Math.Abs(x) > .01f);
    clock.Restart();
    for (frame = 0; frame * 512 < samples.Length * 16000L / rate + 16000; frame++)
    {
        var block = new float[512];
        for (int j = 0; j < block.Length; j++)
        {
            var index = (frame * 512L + j) * rate / 16000;
            if (index < samples.Length) block[j] = samples[index];
        }
        ears.Accept(block);
    }
    var decode = clock.Elapsed.TotalMilliseconds;
    Console.WriteLine(FormattableString.Invariant($"{tts:F1},{samples.Length / (double)rate:F2},{decode:F1},{(detected+1)*32-first*1000.0/rate:F1},{(endpoint+1)*32-last*1000.0/rate:F1},{tail:F1},{partials},{events},{phrase},{text.Trim()}"));
    if (events == 0 || text.Trim().Length == 0) Environment.ExitCode = 1;
}
Console.WriteLine($"Peak working set {Process.GetCurrentProcess().PeakWorkingSet64 / 1048576} MiB");
