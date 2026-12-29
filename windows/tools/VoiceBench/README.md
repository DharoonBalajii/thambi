# Thambi voice benchmark on Windows

The preview runs in Thambi's WinUI application. Use **Voice → Test mic locally** without an account. To ask questions, sign in through Settings and choose **Start voice**. End the session with Escape or End. Closing, minimizing or leaving Voice also stops listening. Use headphones to enable interruption while speaking. For speakers the microphone input is discarded during playback and for 240 ms afterwards.

## Results on this laptop

Windows 11 x64, Ryzen 7 5800H, approximately 16 GB installed RAM. Release configuration, CPU only. The [raw results](results.csv) cover three Lite runs and two earlier comparison runs. Each run omitted the first warm-up phrase. Ten short English prompts were generated locally and fed to the recognizer in 512-sample frames at 16 kHz. No personal microphone recordings, private text or live AI answers were used.

| Lite measurement | Median | 95th percentile |
| --- | ---: | ---: |
| Speech start detection | 165 ms | 195 ms |
| End of speech | 335 ms | 362 ms |
| Final transcription including Moonshine | 92 ms | 151 ms |
| End detection plus final transcription | 422 ms | 468 ms |
| Windows speech synthesis for a short prompt | 20 ms | 50 ms |

- 30 of 30 transcripts matched the ten prompts after ignoring case, punctuation and spaces. Each generated clip triggered one speech event. Half the clips produced nonempty partials. Each process also checked 3.2 seconds of digital silence. This is a small repeated synthetic sample. It gives no human accuracy or accent estimate.
- Peak process working set was 422–424 MiB for the Lite benchmark. Model initialization took 3.97–4.29 seconds with files already present. The WinUI application and other features consume additional memory.
- Endpoint values use audio time, measured from the last sample over 1% amplitude to the end of the frame where Silero fired. Start detection uses the first sample above that threshold. The benchmark feeds frames faster than real time. Final decoding and TTS use elapsed wall time. Percentiles use nearest rank. The sum excludes device buffers, scheduling delays, network and model response time. Subsecond conversation latency remains unverified.
- In earlier trials Zipformer alone returned nonempty text on 3/10 Windows samples and 5/10 Kokoro samples. Different input padding was also evaluated. This led to using Zipformer for interim words and the existing local Moonshine model for every final question.
- Kokoro v1 INT8 produced a median 5,183 ms per short phrase and took 2.85 seconds to generate one second of speech across ten samples. Lite is the default. Balanced warms up Kokoro and uses Windows speech if generation takes at least 90% of the sample duration. The installed Sherpa runtime requires a lexicon for Kokoro.

## Reproduce from the windows directory

Use PowerShell on x64 Windows. The app can fetch Moonshine through Settings. The benchmark checks the streaming model hashes and downloads missing files. Omit the Moonshine argument for a direct Zipformer comparison. Omit --lite for Kokoro.

~~~powershell
$models = Join-Path $env:LOCALAPPDATA 'Thambi/Models'
dotnet run -c Release --project tools/VoiceBench -- "$models/Live" --lite "--moon=$models"
dotnet test Thambi.Portable.slnf -c Release
dotnet test tests/Thambi.Windows.Tests -c Release
~~~

## Integration and limits

- Voice uses WASAPI, [Silero VAD](https://github.com/snakers4/silero-vad), [Zipformer](https://huggingface.co/csukuangfj/sherpa-onnx-streaming-zipformer-en-20M-2023-02-17), Moonshine, and either the Windows voice or [Kokoro](https://huggingface.co/hexgrad/Kokoro-82M). Files come from the model repository and [Sherpa releases](https://github.com/k2-fsa/sherpa-onnx/releases). Check model, voice and pronunciation data licenses before distributing any assets.
- The existing authenticated Thambi Cloud HTTP event stream receives the transcript and up to five completed exchanges. Only this Voice page has the text-only behavior. Ask and existing push-to-talk retain their screen and audio settings. Mic check never calls the answer model. No audio files are written by the session.
- Sentence playback starts as text arrives. A new speech event interrupts the prior turn in headset mode. Already running native synthesis may finish computing, but its result is discarded after cancellation. Unit tests cover late replies and queued audio. Real interruption latency and echo rejection still require a headset and speakers.
- The Windows preview reuses the existing backend and WinUI client. No new Tauri client, WebSocket gateway, PostgreSQL service, server rate limiter or R2 deployment was created. No WebRTC AEC3 or noise suppression is bundled. Restart Voice after a device change. No GPU Quality mode, cross-platform build or live account benchmark has been validated. Test with Indian English speakers, noisy rooms, batteries and 8 GB devices before a public launch.
