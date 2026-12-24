using System.Text.Json.Nodes;
using Thambi.Core.Ai;
using Thambi.Core.Audio;
using Thambi.Core.Pointing;
using Thambi.Core.Routing;
using Thambi.Core.Tags;
using Thambi.Core.Transcription;

namespace Thambi.Core.Tests;

public class AudioTests
{
    private static byte[] FloatStereo(int frames, float value)
    {
        var bytes = new byte[frames * 8];
        for (var i = 0; i < frames * 2; i++) BitConverter.TryWriteBytes(bytes.AsSpan(i * 4), value);
        return bytes;
    }

    [Fact]
    public void Float48kStereo_BecomesSixteenKMono()
    {
        var converter = new PcmConverter(new CaptureFormat(48_000, 2, IsFloat: true, BitsPerSample: 32));
        var output = converter.Convert(FloatStereo(4800, 0.5f)); // 100 ms
        Assert.InRange(output.Length / 2, 1598, 1600);
        var sample = BitConverter.ToInt16(output, 200);
        Assert.InRange(sample, 16000, 16500);
    }

    [Fact]
    public void PartialFrames_AreCarriedBetweenBuffers()
    {
        var format = new CaptureFormat(16_000, 1, IsFloat: false, BitsPerSample: 16);
        var whole = new PcmConverter(format).Convert(new byte[] { 0x10, 0x00, 0x20, 0x00, 0x30, 0x00 });
        var split = new PcmConverter(format);
        var a = split.Convert(new byte[] { 0x10, 0x00, 0x20 });
        var b = split.Convert(new byte[] { 0x00, 0x30, 0x00 });
        Assert.Equal(whole, a.Concat(b).ToArray());
    }

    [Fact]
    public void Clipping_IsClamped()
    {
        var converter = new PcmConverter(new CaptureFormat(16_000, 2, true, 32));
        var output = converter.Convert(FloatStereo(10, 4f));
        Assert.Equal(short.MaxValue, BitConverter.ToInt16(output, 0));
    }

    [Fact]
    public void UnsupportedFormats_Throw() =>
        Assert.Throws<NotSupportedException>(() => new PcmConverter(new CaptureFormat(44_100, 1, true, 64)));

    [Fact]
    public void Loudness_IsZeroForSilence()
    {
        Assert.Equal(0, PcmConverter.Loudness(new byte[64]));
        Assert.True(PcmConverter.Loudness(new byte[] { 0xFF, 0x3F, 0xFF, 0x3F }) > 0.1);
    }

    [Fact]
    public void HandoffBuffer_FlushesInOrderThenStreams()
    {
        var buffer = new AudioHandoffBuffer();
        buffer.Write([1]);
        buffer.Write([2]);
        var received = new List<byte>();
        buffer.Attach(bytes => received.AddRange(bytes));
        buffer.Write([3]);
        Assert.Equal([1, 2, 3], received);
        buffer.Reset();
        buffer.Write([4]);
        Assert.Equal([1, 2, 3], received); // after a reset nothing streams until attached again
        Assert.Equal(1, buffer.PendingBytes);
    }

    [Fact]
    public void HandoffBuffer_IsCapped()
    {
        var buffer = new AudioHandoffBuffer();
        for (var i = 0; i < 40; i++) buffer.Write(new byte[32_000]);
        Assert.True(buffer.PendingBytes <= AudioHandoffBuffer.MaximumBufferedBytes);
    }
}

public class TranscriptTests
{
    [Fact]
    public void Turns_AreJoinedInOrderAndFormattedWins()
    {
        var assembler = new TurnTranscriptAssembler();
        Assert.True(assembler.Feed("""{"type":"Turn","turn_order":0,"transcript":"what is","end_of_turn":false}"""));
        Assert.Equal("what is", assembler.Transcript);
        assembler.Feed("""{"type":"Turn","turn_order":0,"transcript":"What is TCP?","end_of_turn":true,"turn_is_formatted":true}""");
        Assert.True(assembler.LastMessageEndedTurn);
        assembler.Feed("""{"type":"Turn","turn_order":0,"transcript":"what is tcp","end_of_turn":true}""");
        assembler.Feed("""{"type":"Turn","turn_order":1,"transcript":"and udp","end_of_turn":false}""");
        Assert.False(assembler.LastMessageEndedTurn);
        Assert.Equal("What is TCP? and udp", assembler.Transcript);
        Assert.False(assembler.Feed("""{"type":"Begin"}"""));
        Assert.False(assembler.Feed("not json"));
    }

    [Fact]
    public void WebsocketUri_CarriesTheTokenAndKeyterms()
    {
        var uri = TurnTranscriptAssembler.WebsocketUri("tok&en", ["Kerberos", "IPsec"]);
        Assert.Equal("streaming.assemblyai.com", uri.Host);
        var query = Uri.UnescapeDataString(uri.Query);
        Assert.Contains("sample_rate=16000", query);
        Assert.Contains("encoding=pcm_s16le", query);
        Assert.Contains("speech_model=u3-rt-pro", query);
        Assert.Contains("[\"Kerberos\",\"IPsec\"]", query);
        Assert.Contains("token=tok&en", query);
        Assert.DoesNotContain("tok&en", uri.Query); // escaped on the wire
    }
}

public class RequestTests
{
    private static AnswerRequest Request(string model) => new()
    {
        Model = model,
        SystemPrompt = "system",
        UserPrompt = "what is this",
        Images = [new LabeledImage([0xFF, 0xD8, 0xFF, 0xE0], "user's screen (cursor is here) (image dimensions: 1152x720 pixels)")],
        History = [new ConversationTurn("hi", "hello")],
    };

    [Fact]
    public void UnknownModels_FallBackToHaiku()
    {
        var body = AnthropicRequest.Build(Request("openai/gpt-9"));
        Assert.Equal(ModelRouter.HaikuModelId, body["model"]!.GetValue<string>());
        Assert.Equal("disabled", body["thinking"]!["type"]!.GetValue<string>());
        Assert.Null(AnthropicRequest.Build(Request(ModelRouter.SonnetModelId))["thinking"]);
    }

    [Fact]
    public void Body_HasCachingImagesAndHistory()
    {
        var body = AnthropicRequest.Build(Request(ModelRouter.HaikuModelId) with { MaximumOutputTokens = 99_999, SubjectMemoryText = "notes" });
        Assert.Equal(3000, body["max_tokens"]!.GetValue<int>());
        Assert.Equal(1500, AnthropicRequest.Build(Request(ModelRouter.HaikuModelId))["max_tokens"]!.GetValue<int>());
        Assert.True(body["stream"]!.GetValue<bool>());
        var system = body["system"]!.AsArray();
        Assert.Equal("1h", system[0]!["cache_control"]!["ttl"]!.GetValue<string>());
        Assert.Equal("notes", system[1]!["text"]!.GetValue<string>());
        var messages = body["messages"]!.AsArray();
        Assert.Equal(3, messages.Count);
        var content = messages[2]!["content"]!.AsArray();
        Assert.Equal("image/jpeg", content[0]!["source"]!["media_type"]!.GetValue<string>());
        Assert.Contains("image dimensions", content[1]!["text"]!.GetValue<string>());
        Assert.Equal("what is this", content[2]!["text"]!.GetValue<string>());
    }

    [Fact]
    public void MediaType_IsDetectedFromBytes()
    {
        Assert.Equal("image/png", AnthropicRequest.DetectImageMediaType([0x89, 0x50, 0x4E, 0x47, 0x0D]));
        Assert.Equal("image/jpeg", AnthropicRequest.DetectImageMediaType([0xFF, 0xD8]));
    }

    [Fact]
    public void Sse_CollectsTextUsageAndErrors()
    {
        var reader = new SseReader();
        Assert.Null(reader.Feed("event: message_start"));
        reader.Feed("""data: {"type":"message_start","message":{"usage":{"input_tokens":1000,"cache_read_input_tokens":4000}}}""");
        Assert.Equal("Hi", reader.Feed("""data: {"type":"content_block_delta","delta":{"type":"text_delta","text":"Hi"}}"""));
        reader.Feed("""data: {"type":"content_block_delta","delta":{"type":"text_delta","text":" there"}}""");
        reader.Feed("""data: {"type":"message_delta","usage":{"output_tokens":20}}""");
        reader.Feed("""data: {"type":"message_stop"}""");
        Assert.True(reader.IsDone);
        Assert.Equal("Hi there", reader.Text);
        Assert.Equal(new TokenUsage(1000, 4000, 0, 20), reader.Usage);
        Assert.True(reader.Usage.Rupees > 0);

        var failing = new SseReader();
        failing.Feed("""data: {"type":"error","error":{"type":"overloaded_error"}}""");
        Assert.Equal("overloaded_error", failing.ErrorType);
    }
}

public class TagTests
{
    [Fact]
    public void Points_FollowTheirSentences()
    {
        var result = PointTagParser.Parse("Click File. [POINT:10,20:file] Then Save. [POINT:30,40:save:screen2]");
        Assert.Equal("Click File. Then Save.", result.SpokenText);
        Assert.Equal(2, result.Targets.Count);
        Assert.Equal(new PointD(10, 20), result.SpeechSegments[0].Target!.Coordinate);
        Assert.Equal(2, result.Targets[1].ScreenNumber);
        Assert.Equal("save", result.Targets[1].Label);
    }

    [Fact]
    public void NoneAndNoTags_GiveNoTargets()
    {
        Assert.Empty(PointTagParser.Parse("just talk. [POINT:none]").Targets);
        Assert.Equal("plain", PointTagParser.Parse("plain").SpokenText);
    }

    [Fact]
    public void StackedTargets_AreSpreadOverSentences()
    {
        var result = PointTagParser.Parse("First this. Then that. [POINT:1,1:a] [POINT:2,2:b]");
        Assert.Equal(2, result.SpeechSegments.Count(s => s.Target is not null));
        Assert.Equal("a", result.SpeechSegments[0].Target!.Label);
    }

    [Fact]
    public void Targets_AreCapped()
    {
        var text = string.Concat(Enumerable.Range(0, 20).Select(i => $"Step {i}. [POINT:{i},{i}:s{i}] "));
        Assert.Equal(PointTagParser.MaximumPointTargetsPerAnswer, PointTagParser.Parse(text).Targets.Count);
    }

    [Fact]
    public void Marks_AreExtractedValidatedAndCapped()
    {
        var (text, events) = TimedTags.Extract("Look here. [MARK:box:10,10,200,50:title] [MARK:circle:5,5:bad] [STEP] done");
        Assert.Equal(2, events.Count);
        var mark = Assert.IsType<TimedEvent.Mark>(events[0]);
        Assert.Equal(MarkKind.Box, mark.Tag.Kind);
        Assert.IsType<TimedEvent.RevealStep>(events[1]);
        Assert.Equal("Look here. done", TimedTags.Stripped(text));
        var many = string.Concat(Enumerable.Repeat("[MARK:circle:5,5,5:x] ", 20));
        Assert.Equal(TimedTags.MaximumMarksPerAnswer, TimedTags.Extract(many).Events.Count);
    }
}

public class ScreenMappingTests
{
    private static ScreenCapture Capture(RectD bounds, double scale, bool cursor, int width = 1152) =>
        new([], "s", cursor, bounds, scale, width, (int)(width * bounds.Height / bounds.Width));

    [Fact]
    public void Points_ScaleByTheMonitorsDpi()
    {
        // A 4K monitor at 150 %: 2560 × 1440 logical units, screenshot 1152 × 648.
        var captures = new[] { Capture(new RectD(0, 0, 3840, 2160), 1.5, cursor: true) };
        var resolved = ScreenMapping.Resolve(new PointTarget(new PointD(576, 324), "middle", null), captures, [null])!;
        Assert.Equal(0, resolved.MonitorIndex);
        Assert.Equal(1280, resolved.LocalPoint.X, 3);
        Assert.Equal(720, resolved.LocalPoint.Y, 3);
        var clamped = ScreenMapping.Resolve(new PointTarget(new PointD(5000, -3), null, null), captures, [null])!;
        Assert.Equal(new PointD(2560, 0), clamped.LocalPoint);
    }

    [Fact]
    public void ScreenNumbers_PickTheMonitorElseTheCursorOne()
    {
        var captures = new[] { Capture(new RectD(0, 0, 1920, 1080), 1, cursor: false), Capture(new RectD(1920, 0, 1920, 1080), 1, cursor: true) };
        Assert.Equal(0, ScreenMapping.MonitorIndexFor(1, captures));
        Assert.Equal(1, ScreenMapping.MonitorIndexFor(null, captures));
        Assert.Equal(1, ScreenMapping.MonitorIndexFor(7, captures));
        Assert.Null(ScreenMapping.MonitorIndexFor(null, []));
        Assert.Contains("secondary", ScreenMapping.LabelFor(0, 2, false));
        Assert.Equal("user's screen (cursor is here)", ScreenMapping.LabelFor(0, 1, true));
    }

    [Fact]
    public void ScreenshotSize_KeepsAspect()
    {
        Assert.Equal((1152, 648), ScreenMapping.ScreenshotSize(3840, 2160, 1152));
        Assert.Equal((648, 1152), ScreenMapping.ScreenshotSize(1080, 1920, 1152));
    }

    [Fact]
    public void Marks_BecomeLogicalRects()
    {
        var captures = new[] { Capture(new RectD(0, 0, 2304, 1440), 2, cursor: true) }; // logical 1152 × 720
        var box = ScreenMapping.Resolve(new MarkTag(MarkKind.Box, [100, 200, 10, 20], "b", null), captures)!;
        Assert.Equal(new RectD(10, 20, 90, 180), box.LocalRect);
        var underline = ScreenMapping.Resolve(new MarkTag(MarkKind.Underline, [10, 50, 200, 60], "u", null), captures)!;
        Assert.Equal(60, underline.LocalRect.Y);
        Assert.Equal(0, underline.LocalRect.Height);
        var circle = ScreenMapping.Resolve(new MarkTag(MarkKind.Circle, [100, 100, 1], "c", null), captures)!;
        Assert.Equal(16, circle.LocalRect.Width); // radius clamped to at least 8
        Assert.Null(ScreenMapping.Resolve(new MarkTag(MarkKind.Box, [10, 10, 11, 50], "thin", null), captures));
    }

    [Fact]
    public void Pointer_StaysOnScreen()
    {
        var size = new SizeD(1280, 800);
        foreach (var target in new[] { new PointD(5, 5), new PointD(1275, 795), new PointD(640, 400) })
        {
            var scene = PointerScene.For(target, "label", size, null);
            Assert.InRange(scene.Buddy.X, 0, size.Width);
            Assert.InRange(scene.Buddy.Y, 0, size.Height);
            Assert.True(scene.Bounds.Contains(target));
        }
        Assert.Equal(0.5, Easing.InOutCubic(0.5), 6);
    }

    [Fact]
    public void Busyness_PushesTheBuddyToEmptySpace()
    {
        // Left half busy, right half empty: the buddy should rest to the right of a central target.
        const int w = 64, h = 40;
        var pixels = new byte[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w / 2; x++)
                pixels[y * w + x] = (byte)(x / 2 % 2 == 0 ? 0 : 255); // 2-px stripes: edges everywhere
        var size = new SizeD(1280, 800);
        var map = ScreenBusynessMap.FromGrayscale(pixels, w, h, size);
        var target = new PointD(640, 400);
        var buddy = TargetArrowLayout.BestBuddyRestingPosition(target, size, TargetArrowLayout.EstimatedBubbleSize("x"), map);
        Assert.True(buddy.X > target.X, $"buddy at {buddy.X}");
    }
}
