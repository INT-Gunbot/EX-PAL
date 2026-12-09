using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Media;
using System.Speech.Synthesis;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Windows.Foundation;
using DataReader = Windows.Storage.Streams.DataReader;
using WindowsVoice = Windows.Media.SpeechSynthesis;

internal sealed class PetSpeech : IDisposable
{
    internal const string WindowsDefault = "@windows-default";
    internal const string Yunxi = "@kokoro-yunxi";
    internal const string KokoroPrefix = "@kokoro-";
    internal const string PiperHuayan = "@piper-huayan";
    internal const string EdgeBilingual = "@edge-bilingual";
    internal const string EdgeKeita = "@edge-keita";
    internal const string EdgeYunyang = "@edge-yunyang";
    internal const string EdgeYunjian = "@edge-yunjian";
    internal const string LocalBilingual = "@local-bilingual";
    internal const string QuickMandarin = "@windows-mandarin-male";
    private static readonly string VoiceDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EX-PAL", "voice");
    private static readonly string Python = Path.Combine(VoiceDirectory, ".venv", "Scripts", "python.exe");
    private static readonly string Runtime = Path.Combine(VoiceDirectory, "runtime");
    private static readonly string Reference = Path.Combine(VoiceDirectory, "reference.wav");
    private static readonly string Kokoro = Path.Combine(VoiceDirectory, "kokoro");
    private static readonly string KokoroScript = Path.Combine(
        Path.GetDirectoryName(typeof(PetSpeech).Assembly.Location), "kokoro_voice.py");
    private static readonly string PiperHuayanModel = Path.Combine(VoiceDirectory, "huayan", "zh_CN-huayan-medium.onnx");
    private static readonly string PiperHuayanConfig = PiperHuayanModel + ".json";
    private static readonly string PiperScript = Path.Combine(
        Path.GetDirectoryName(typeof(PetSpeech).Assembly.Location), "piper_voice.py");
    private static readonly string EdgePython = Path.Combine(VoiceDirectory, "edge", "Scripts", "python.exe");
    private static readonly string EdgeScript = Path.Combine(
        Path.GetDirectoryName(typeof(PetSpeech).Assembly.Location), "edge_voice.py");
    private static readonly string WorkerScript = Path.Combine(
        Path.GetDirectoryName(typeof(PetSpeech).Assembly.Location), "tts_worker.py");
    private static readonly object workerLock = new object();
    private static PetTtsWorker worker;

    private readonly Action<int> mouthChanged;
    private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
    private readonly Stopwatch playback = new Stopwatch();
    private CancellationTokenSource synthesis;
    private SoundPlayer player;
    private Action playbackFinished;
    private int[] mouths = new int[0];

    internal PetSpeech(Action<int> mouthChanged)
    {
        this.mouthChanged = mouthChanged;
        timer.Tick += delegate
        {
            int frame = (int)(playback.Elapsed.TotalSeconds * 40);
            if (frame >= mouths.Length)
            {
                var finished = playbackFinished;
                ReleaseAudio();
                if (finished != null) finished();
            }
            else mouthChanged(mouths[frame]);
        };
    }

    internal static bool HasReferenceVoice
    {
        get
        {
            return File.Exists(Python) && File.Exists(Reference) &&
                File.Exists(Path.Combine(Runtime, "infer_onnx.py")) &&
                File.Exists(Path.Combine(Runtime, "models", "MOSS-TTS-Nano-100M-ONNX", "moss_tts_global_shared.data")) &&
                File.Exists(Path.Combine(Runtime, "models", "MOSS-Audio-Tokenizer-Nano-ONNX", "moss_audio_tokenizer_encode.data"));
        }
    }

    internal static bool HasYunxiVoice
    {
        get
        {
            return File.Exists(Python) && File.Exists(KokoroScript) &&
                File.Exists(Path.Combine(Kokoro, "model.int8.onnx")) && File.Exists(Path.Combine(Kokoro, "voices.bin"));
        }
    }

    internal static bool HasPiperHuayan
    {
        get
        {
            return File.Exists(Python) && File.Exists(PiperScript) &&
                File.Exists(PiperHuayanModel) && File.Exists(PiperHuayanConfig);
        }
    }

    internal static bool HasEdgeVoice
    {
        get { return File.Exists(EdgePython) && File.Exists(EdgeScript); }
    }

    internal static bool HasWorker
    {
        get { return File.Exists(Python) && File.Exists(WorkerScript); }
    }

    private static PetTtsWorker Worker
    {
        get
        {
            lock (workerLock)
            {
                if (worker == null)
                {
                    worker = new PetTtsWorker(Python, WorkerScript, VoiceDirectory);
                    AppDomain.CurrentDomain.ProcessExit += delegate { worker.Dispose(); };
                }
                return worker;
            }
        }
    }

    internal static void WarmupWorker()
    {
        if (!HasWorker) return;
        try
        {
            Worker.Ready();
            // Load the Kokoro model now, in the background at startup, so the first
            // spoken reply does not pay the multi-second model initialization cost.
            Worker.Synthesize("warmup", null, 0, "", 0, "", 60000);
        }
        catch (Exception ex)
        {
            try
            {
                File.AppendAllText(Path.Combine(VoiceDirectory, "worker-warmup.log"),
                    DateTime.Now.ToString("s") + " " + ex.ToString() + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static bool IsJapanese(string text)
    {
        int kana = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if ((c >= '\u3040' && c <= '\u30FF') || (c >= '\uFF66' && c <= '\uFF9D')) kana++;
        }
        return kana >= 2;
    }

    private static string EdgeVoiceId(string voice, string text)
    {
        if (!HasEdgeVoice) return null;
        if (voice == EdgeYunyang) return "zh-CN-YunyangNeural";
        if (voice == EdgeYunjian) return "zh-CN-YunjianNeural";
        if (voice == EdgeKeita) return "ja-JP-KeitaNeural";
        if (voice == EdgeBilingual) return IsJapanese(text) ? "ja-JP-KeitaNeural" : "zh-CN-YunyangNeural";
        if (voice == LocalBilingual) return IsJapanese(text) ? "ja-JP-KeitaNeural" : null;
        return null;
    }

    internal static KeyValuePair<int, string>[] KokoroMandarinVoices
    {
        get
        {
            return new[]
            {
                new KeyValuePair<int, string>(46, "小北"),
                new KeyValuePair<int, string>(47, "小妮"),
                new KeyValuePair<int, string>(48, "小忆"),
                new KeyValuePair<int, string>(49, "云健"),
                new KeyValuePair<int, string>(50, "云希"),
                new KeyValuePair<int, string>(51, "云夏"),
                new KeyValuePair<int, string>(52, "云扬")
            };
        }
    }

    internal static int KokoroSpeaker(string voice)
    {
        if (String.IsNullOrEmpty(voice)) return 0;
        if (voice == Yunxi) return 50;
        if (!voice.StartsWith(KokoroPrefix, StringComparison.Ordinal)) return 0;
        int sid;
        return Int32.TryParse(voice.Substring(KokoroPrefix.Length), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out sid) ? sid : 0;
    }

    internal static string QuickMandarinName
    {
        get
        {
            var voice = FindMandarinVoice();
            return voice == null ? null : voice.DisplayName;
        }
    }

    private static WindowsVoice.VoiceInformation FindMandarinVoice()
    {
        try
        {
            return WindowsVoice.SpeechSynthesizer.AllVoices
                .Where(voice => voice.Language == "zh-CN" && voice.Gender == WindowsVoice.VoiceGender.Male)
                .OrderByDescending(voice => voice.Id.IndexOf("Kangkang", StringComparison.OrdinalIgnoreCase) >= 0)
                .FirstOrDefault();
        }
        catch (Exception ex)
        {
            if (!(ex is TypeLoadException || ex is System.Runtime.InteropServices.COMException)) throw;
            return null;
        }
    }

    internal async void Speak(string text, string voice, int rate, Action<string> status = null, Action finished = null)
    {
        Stop();
        if (String.IsNullOrWhiteSpace(text)) return;
        var run = new CancellationTokenSource();
        synthesis = run;
        try
        {
            bool reference = String.IsNullOrEmpty(voice) && HasReferenceVoice;
            int kokoroSid = KokoroSpeaker(voice);
            if (kokoroSid > 0 && !HasYunxiVoice) kokoroSid = 0;
            bool piper = voice == PiperHuayan && HasPiperHuayan;
            string edgeVoice = EdgeVoiceId(voice, text);
            if (kokoroSid == 0 && voice == LocalBilingual && !IsJapanese(text) && HasYunxiVoice) kokoroSid = 52;
            DebugLog("speak voice=" + (voice ?? "") + " edge=" + (edgeVoice ?? "") +
                " kokoro=" + kokoroSid + " piper=" + piper + " chunks=" + SpeechChunks(text).Count + " len=" + text.Length);
            bool spoken = false;
            if (reference || kokoroSid > 0 || piper || !String.IsNullOrEmpty(edgeVoice))
            {
                var chunks = SpeechChunks(text);
                if (chunks.Count > 1)
                {
                    // Kokoro synthesis time scales with text length (~1.3s for 3 chars,
                    // ~4s for 16). Split an overlong opening at its first comma so the
                    // first sound arrives sooner; the tail is queued as the next chunk.
                    if (chunks[0].Length > 12)
                    {
                        for (int i = 6; i < chunks[0].Length && i < 16; i++)
                        {
                            if ("，,、".IndexOf(chunks[0][i]) >= 0)
                            {
                                chunks.Insert(1, chunks[0].Substring(i + 1));
                                chunks[0] = chunks[0].Substring(0, i + 1);
                                break;
                            }
                        }
                    }
                    // The TTS worker processes requests serially, so the opening MUST be
                    // queued first. Queueing background chunks before it made the opening
                    // wait behind every other sentence. Give the opening a short head start
                    // so its request reaches the worker before the rest are queued.
                    string opening = chunks[0];
                    Task<byte[]> firstTask = Task.Run(() =>
                        MakeWave(opening, voice, rate, reference, kokoroSid, piper, edgeVoice, run.Token));
                    await Task.Delay(60);
                    var pending = new List<Task<byte[]>>();
                    for (int i = 1; i < chunks.Count; i++)
                    {
                        string piece = chunks[i];
                        pending.Add(Task.Run(() =>
                            MakeWave(piece, voice, rate, reference, kokoroSid, piper, edgeVoice, run.Token)));
                    }
                    byte[] first = await firstTask;
                    if (run.IsCancellationRequested) return;
                    if (first != null)
                    {
                        spoken = true;
                        await PlayWaveAsync(first, run.Token);
                        foreach (Task<byte[]> task in pending)
                        {
                            byte[] next;
                            try { next = await task; }
                            catch (OperationCanceledException) { return; }
                            if (run.IsCancellationRequested) return;
                            if (next != null) await PlayWaveAsync(next, run.Token);
                        }
                    }
                }
                if (!spoken)
                foreach (string chunk in chunks)
                {
                    string piece = chunk;
                    byte[] wave = await Task.Run(() =>
                        MakeWave(piece, voice, rate, reference, kokoroSid, piper, edgeVoice, run.Token));
                    if (run.IsCancellationRequested) return;
                    if (wave == null) break;
                    spoken = true;
                    await PlayWaveAsync(wave, run.Token);
                    if (kokoroSid == 0 && !piper && !reference) break; // edge chunks are already split
                }
            }
            if (!spoken)
            {
                byte[] wave = await Task.Run(() => MakeWave(text, voice, rate, reference, kokoroSid, piper, edgeVoice, run.Token));
                if (run.IsCancellationRequested) return;
                if (wave == null && status != null) status("所选音色暂时不可用，已切换到 Windows 语音。");
                if (wave == null) wave = await Task.Run(() => WindowsWave(text, voice, rate, run.Token));
                if (run.IsCancellationRequested || wave == null) return;
                await PlayWaveAsync(wave, run.Token);
            }
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is Win32Exception ||
                  ex is InvalidOperationException || ex is ArgumentException || ex is OperationCanceledException ||
                  ex is System.Runtime.InteropServices.COMException)) throw;
            DebugLog("speak failed " + ex.GetType().Name + ": " + ex.Message);
            if (!run.IsCancellationRequested)
            {
                ReleaseAudio();
                if (status != null) status("无法播放语音，请检查 Windows 音频设备。");
            }
        }
        finally
        {
            bool notify = !run.IsCancellationRequested;
            if (synthesis == run) synthesis = null;
            run.Dispose();
            if (notify && finished != null) finished();
        }
    }

    private static void DebugLog(string line)
    {
        try
        {
            File.AppendAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PAL-Agent", "ex-pal-speak.log"),
                DateTime.Now.ToString("s") + " " + line + Environment.NewLine);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    private static byte[] SynthChunk(string piece, string voice, int rate, bool reference, int kokoroSid, bool piper,
        string edgeVoice, CancellationToken token)
    {
        DebugLog("prefetch synth " + piece.Length + " chars");
        byte[] wave = MakeWave(piece, voice, rate, reference, kokoroSid, piper, edgeVoice, token).GetAwaiter().GetResult();
        DebugLog("prefetch done " + (wave == null ? "null" : wave.Length.ToString()));
        return wave;
    }
    private static byte[] PrefetchWaves(IList<string> chunks, string voice, int rate, bool reference, int kokoroSid, bool piper, string edgeVoice, CancellationToken token)
    {
        var gate = new SemaphoreSlim(4);
        var tasks = new List<Task<byte[]>>();
        foreach (string chunk in chunks)
        {
            string piece = chunk;
            tasks.Add(Task.Run(() => SynthChunk(piece, voice, rate, reference, kokoroSid, piper, edgeVoice, token)));
        }
        try { Task.WaitAll(tasks.ToArray()); }
        catch (AggregateException) { return null; }
        var waves = new List<byte[]>();
        foreach (var task in tasks)
        {
            if (task.Status != TaskStatus.RanToCompletion || task.Result == null) return null;
            waves.Add(task.Result);
        }
        byte[] joined = ConcatWaves(waves);
        DebugLog("prefetch chunks=" + waves.Count + " joined=" + (joined == null ? 0 : joined.Length));
        return joined;
    }

    private static byte[] ConcatWaves(IList<byte[]> waves)
    {
        if (waves.Count == 0) return null;
        if (waves.Count == 1) return waves[0];
        var samples = new List<byte[]>();
        int channels = 1;
        int sampleRate = 24000;
        int bits = 16;
        int blockAlign = 2;
        foreach (byte[] wave in waves)
        {
            if (wave.Length < 44 || Encoding.ASCII.GetString(wave, 0, 4) != "RIFF") return null;
            int pos = 12;
            int dataOffset = -1;
            int dataLength = 0;
            while (pos + 8 <= wave.Length)
            {
                string id = Encoding.ASCII.GetString(wave, pos, 4);
                int size = BitConverter.ToInt32(wave, pos + 4);
                if (id == "fmt " && pos + 8 + 16 <= wave.Length)
                {
                    channels = BitConverter.ToInt16(wave, pos + 10);
                    sampleRate = BitConverter.ToInt32(wave, pos + 12);
                    bits = BitConverter.ToInt16(wave, pos + 22);
                    blockAlign = BitConverter.ToInt16(wave, pos + 20);
                }
                else if (id == "data")
                {
                    dataOffset = pos + 8;
                    dataLength = Math.Min(size, wave.Length - dataOffset);
                    break;
                }
                pos += 8 + size + (size & 1);
            }
            if (dataOffset < 0) return null;
            byte[] pcm = new byte[dataLength];
            Buffer.BlockCopy(wave, dataOffset, pcm, 0, dataLength);
            samples.Add(pcm);
        }
        int total = 0;
        foreach (byte[] pcm in samples) total += pcm.Length;
        using (var result = new MemoryStream())
        {
            var writer = new BinaryWriter(result);
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + total);
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)channels);
            writer.Write(sampleRate);
            writer.Write(sampleRate * channels * bits / 8);
            writer.Write((short)blockAlign);
            writer.Write((short)bits);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(total);
            foreach (byte[] pcm in samples) writer.Write(pcm);
            writer.Flush();
            return result.ToArray();
        }
    }
    private Task PlayWaveAsync(byte[] wave, CancellationToken token)
    {
        var done = new TaskCompletionSource<bool>();
        mouths = ReadMouths(wave);
        player = new SoundPlayer(new MemoryStream(wave, false));
        player.Load();
        player.Play();
        playbackFinished = delegate { done.TrySetResult(true); };
        playback.Restart();
        timer.Start();
        mouthChanged(mouths.Length > 0 ? mouths[0] : 0);
        token.Register(delegate { done.TrySetCanceled(); });
        return done.Task;
    }

    private static IList<string> SpeechChunks(string text)
    {
        var chunks = new List<string>();
        var buffer = new StringBuilder();
        foreach (char c in text)
        {
            buffer.Append(c);
            bool hard = "。！？!?；;\n".IndexOf(c) >= 0;
            bool soft = "，,、".IndexOf(c) >= 0 && buffer.Length >= 18;
            if (hard || soft || buffer.Length >= 60)
            {
                string chunk = buffer.ToString().Trim();
                if (chunk.Length > 0) chunks.Add(chunk);
                buffer.Clear();
            }
        }
        string tail = buffer.ToString().Trim();
        if (tail.Length > 0) chunks.Add(tail);
        if (chunks.Count == 0) chunks.Add(text);
        return chunks;
    }

    internal void Stop()
    {
        if (synthesis != null) synthesis.Cancel();
        ReleaseAudio();
    }

    public void Dispose() { Stop(); }

    private static async Task<byte[]> MakeWave(string text, string voice, int rate, bool reference, int kokoroSid,
        bool piper, string edgeVoice, CancellationToken token)
    {
        if (voice == QuickMandarin)
        {
            try { return await QuickMandarinWave(text, rate, token).ConfigureAwait(false); }
            catch (Exception ex)
            {
                if (!(ex is InvalidDataException || ex is TypeLoadException ||
                      ex is System.Runtime.InteropServices.COMException)) throw;
                return null;
            }
        }
        if (reference || kokoroSid > 0 || piper)
        {
            byte[] cached = WorkerWave(text, null, kokoroSid, piper, rate, token);
            if (cached != null) return cached;
            return Render(text, rate, kokoroSid, piper, token);
        }
        if (!String.IsNullOrEmpty(edgeVoice))
        {
            byte[] fast = WorkerWave(text, edgeVoice, 0, false, rate, token);
            if (fast != null) return fast;
            return RenderEdge(text, edgeVoice, rate, token);
        }
        return WindowsWave(text, voice, rate, token);
    }

    internal static byte[] JoinProbe(string text)
    {
        var chunks = SpeechChunks(text);
        if (chunks.Count < 2) return null;
        return PrefetchWaves(chunks, EdgeBilingual, 0, false, 0, false, "zh-CN-YunyangNeural", CancellationToken.None);
    }
    internal static byte[] ProbeWave(string text, string voice, int rate)
    {
        bool reference = String.IsNullOrEmpty(voice) && HasReferenceVoice;
        int kokoroSid = KokoroSpeaker(voice);
        if (kokoroSid > 0 && !HasYunxiVoice) kokoroSid = 0;
        bool piper = voice == PiperHuayan && HasPiperHuayan;
        string edgeVoice = EdgeVoiceId(voice, text);
        if (kokoroSid == 0 && voice == LocalBilingual && !IsJapanese(text) && HasYunxiVoice) kokoroSid = 52;
        return MakeWave(text, voice, rate, reference, kokoroSid, piper, edgeVoice, CancellationToken.None)
            .GetAwaiter().GetResult();
    }

    internal static async Task<byte[]> QuickMandarinWave(string text, int rate, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var selected = FindMandarinVoice();
        if (selected == null) return null;
        using (var speaker = new WindowsVoice.SpeechSynthesizer())
        {
            speaker.Voice = selected;
            speaker.Options.SpeakingRate = Math.Pow(1.075, Math.Max(-4, Math.Min(4, rate)));
            using (var audio = await ReadWinRt(speaker.SynthesizeTextToStreamAsync(text), token).ConfigureAwait(false))
            using (var reader = new DataReader(audio.GetInputStreamAt(0)))
            {
                var output = new byte[checked((int)audio.Size)];
                if (await ReadWinRt(reader.LoadAsync((uint)output.Length), token).ConfigureAwait(false) != (uint)output.Length)
                    throw new InvalidDataException("Windows Mandarin synthesis returned incomplete audio.");
                reader.ReadBytes(output);
                return output;
            }
        }
    }

    private static async Task<T> ReadWinRt<T>(IAsyncOperation<T> operation, CancellationToken token)
    {
        try
        {
            using (token.Register(operation.Cancel))
            {
                while (operation.Status == AsyncStatus.Started)
                    await Task.Delay(10).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return operation.GetResults();
            }
        }
        finally { operation.Close(); }
    }

    private void ReleaseAudio()
    {
        playbackFinished = null;
        timer.Stop();
        playback.Reset();
        if (player != null)
        {
            player.Stop();
            player.Stream.Dispose();
            player.Dispose();
            player = null;
        }
        mouths = new int[0];
        mouthChanged(0);
    }

    private static byte[] Render(string text, int rate, int kokoroSid, bool piper, CancellationToken token)
    {
        string name = Path.Combine(SpeechTempDirectory(), "ex-pal-speech-" + Guid.NewGuid().ToString("N"));
        string input = name + ".txt";
        string output = name + ".wav";
        try
        {
            token.ThrowIfCancellationRequested();
            File.WriteAllText(input, text, new UTF8Encoding(false));
            var start = new ProcessStartInfo
            {
                FileName = Python, WorkingDirectory = kokoroSid > 0 || piper ? VoiceDirectory : Runtime,
                UseShellExecute = false, CreateNoWindow = true,
                Arguments = kokoroSid > 0
                    ? "\"" + KokoroScript + "\" \"" + Kokoro + "\" \"" + input + "\" \"" + output + "\" " + rate + " " + kokoroSid
                    : piper
                        ? "\"" + PiperScript + "\" \"" + PiperHuayanModel + "\" \"" + PiperHuayanConfig + "\" \"" + input +
                            "\" \"" + output + "\" " + rate
                        : "infer_onnx.py --text-file \"" + input + "\" --prompt-audio-path \"" + Reference +
                            "\" --output-audio-path \"" + output + "\" --cpu-threads 4 --seed 42 --disable-wetext-processing"
            };
            start.EnvironmentVariables["HF_HUB_OFFLINE"] = "1";
            start.EnvironmentVariables["HF_HUB_DISABLE_TELEMETRY"] = "1";
            using (var process = Process.Start(start))
            using (token.Register(() => StopProcess(process)))
            {
                if (!process.WaitForExit(kokoroSid > 0 ? 20000 : piper ? 60000 : 90000))
                {
                    StopProcess(process);
                    process.WaitForExit(3000);
                    return null;
                }
                token.ThrowIfCancellationRequested();
                if (process.ExitCode != 0 || !File.Exists(output)) return null;
                var wave = File.ReadAllBytes(output);
                if (kokoroSid == 0 && !piper && rate != 0) SetWaveRate(wave, rate);
                return wave;
            }
        }
        catch (Win32Exception) { return null; }
        finally
        {
            File.Delete(input);
            File.Delete(output);
        }
    }

    private static byte[] RenderEdge(string text, string voiceId, int rate, CancellationToken token)
    {
        string name = Path.Combine(SpeechTempDirectory(), "ex-pal-edge-" + Guid.NewGuid().ToString("N"));
        string input = name + ".txt";
        string output = name + ".wav";
        try
        {
            token.ThrowIfCancellationRequested();
            File.WriteAllText(input, text, new UTF8Encoding(false));
            var start = new ProcessStartInfo
            {
                FileName = EdgePython, WorkingDirectory = VoiceDirectory,
                UseShellExecute = false, CreateNoWindow = true,
                Arguments = "\"" + EdgeScript + "\" \"" + voiceId + "\" \"" + input + "\" \"" + output + "\" " + rate
            };
            using (var process = Process.Start(start))
            using (token.Register(() => StopProcess(process)))
            {
                if (!process.WaitForExit(60000))
                {
                    StopProcess(process);
                    process.WaitForExit(3000);
                    return null;
                }
                token.ThrowIfCancellationRequested();
                if (process.ExitCode != 0 || !File.Exists(output)) return null;
                return File.ReadAllBytes(output);
            }
        }
        catch (Win32Exception) { return null; }
        finally
        {
            File.Delete(input);
            File.Delete(output);
        }
    }

    private static byte[] WorkerWave(string text, string edgeVoice, int kokoroSid, bool piper, int rate, CancellationToken token)
    {
        if (!HasWorker) return null;
        string output = Path.Combine(SpeechTempDirectory(),
            "ex-pal-fast-" + Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            token.ThrowIfCancellationRequested();
            bool ok = Worker.Synthesize(edgeVoice != null ? "edge" : (piper ? "piper-huayan" : "kokoro"),
                edgeVoice, kokoroSid, text, rate, output, kokoroSid > 0 ? 60000 : 60000);
            token.ThrowIfCancellationRequested();
            if (!ok || !File.Exists(output)) return null;
            return File.ReadAllBytes(output);
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException || ex is Win32Exception ||
                  ex is InvalidOperationException || ex is OperationCanceledException)) throw;
            return null;
        }
        finally
        {
            try { File.Delete(output); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static string SpeechTempDirectory()
    {
        string temp = Path.GetTempPath();
        try
        {
            string probe = Path.Combine(temp, ".ex-pal-probe-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return temp;
        }
        catch (Exception ex)
        {
            if (!(ex is UnauthorizedAccessException || ex is IOException)) throw;
            return Environment.CurrentDirectory;
        }
    }

    private static void StopProcess(Process process)
    {
        try { if (!process.HasExited) process.Kill(); }
        catch (InvalidOperationException) { }
        catch (Win32Exception) { }
    }

    private static byte[] WindowsWave(string text, string voice, int rate, CancellationToken token)
    {
        using (var speaker = new SpeechSynthesizer())
        using (var output = new MemoryStream())
        {
            token.ThrowIfCancellationRequested();
            PetChat.ApplyVoice(speaker, voice, rate);
            speaker.SetOutputToWaveStream(output);
            speaker.Speak(text);
            token.ThrowIfCancellationRequested();
            return output.ToArray();
        }
    }

    private static void SetWaveRate(byte[] wave, int rate)
    {
        using (var reader = new BinaryReader(new MemoryStream(wave)))
        {
            ValidateWave(reader);
            if (FindChunk(reader, "fmt ") < 16) throw new InvalidDataException("Missing WAV format.");
            reader.ReadUInt16();
            ushort channels = reader.ReadUInt16();
            int sampleRate = reader.ReadInt32();
            int adjusted = (int)Math.Round(sampleRate * Math.Pow(1.075, Math.Max(-4, Math.Min(4, rate))));
            Buffer.BlockCopy(BitConverter.GetBytes(adjusted), 0, wave, (int)reader.BaseStream.Position - 4, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(adjusted * channels * 2), 0, wave, (int)reader.BaseStream.Position, 4);
        }
    }

    private static void ValidateWave(BinaryReader reader)
    {
        if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "RIFF")
            throw new InvalidDataException("Invalid wave sample.");
        reader.ReadInt32();
        if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "WAVE")
            throw new InvalidDataException("Invalid wave sample.");
    }

    private static int FindChunk(BinaryReader reader, string wanted)
    {
        var stream = reader.BaseStream;
        while (stream.Position + 8 <= stream.Length)
        {
            string name = Encoding.ASCII.GetString(reader.ReadBytes(4));
            int length = reader.ReadInt32();
            if (length < 0 || stream.Position + length > stream.Length) break;
            if (name == wanted) return length;
            stream.Position += length + (length & 1);
        }
        throw new InvalidDataException("Missing WAV " + wanted + " chunk.");
    }

    internal static int[] ReadMouths(byte[] wave)
    {
        using (var reader = new BinaryReader(new MemoryStream(wave, false)))
        {
            ValidateWave(reader);
            int formatLength = FindChunk(reader, "fmt ");
            if (formatLength < 16 || reader.ReadUInt16() != 1)
                throw new InvalidDataException("Expected PCM audio for mouth tracking.");
            int channels = reader.ReadUInt16();
            int sampleRate = reader.ReadInt32();
            reader.ReadInt32();
            reader.ReadUInt16();
            if (reader.ReadUInt16() != 16 || channels < 1 || channels > 2 || sampleRate < 8000 || sampleRate > 96000)
                throw new InvalidDataException("Unsupported audio format for mouth tracking.");
            reader.BaseStream.Position += formatLength - 16 + (formatLength & 1);
            int sampleCount = FindChunk(reader, "data") / 2;
            int audioFrames = sampleCount / channels;
            int windowCount = (int)Math.Ceiling(audioFrames * 40.0 / sampleRate);
            if (windowCount == 0) throw new InvalidDataException("Empty speech audio.");
            var levels = new double[windowCount];
            for (int i = 0, previousEnd = 0; i < levels.Length; i++)
            {
                int end = Math.Min(audioFrames, (int)((long)(i + 1) * sampleRate / 40));
                int count = (end - previousEnd) * channels;
                double energy = 0;
                for (int j = 0; j < count; j++)
                {
                    double sample = reader.ReadInt16() / 32768.0;
                    energy += sample * sample;
                }
                levels[i] = count == 0 ? 0 : Math.Sqrt(energy / count);
                previousEnd = end;
            }
            double peak = levels.Max();
            double quiet = Math.Max(.009, peak * .12);
            double wide = Math.Max(.028, peak * .40);
            return levels.Select(level => level < quiet ? 1 : level < wide ? 2 : 3).ToArray();
        }
    }
}
