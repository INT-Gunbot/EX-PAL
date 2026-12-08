using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

internal sealed class PetTtsWorker : IDisposable
{
    private readonly string python;
    private readonly string script;
    private readonly string directory;
    private readonly object gate = new object();
    private Process process;
    private StreamWriter input;
    private StreamReader output;

    internal PetTtsWorker(string python, string script, string directory)
    {
        this.python = python;
        this.script = script;
        this.directory = directory;
    }

    internal bool Ready()
    {
        lock (gate) return Ensure();
    }

    private static void Trace(string message)
    {
        try
        {
            File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pet-tts-trace.log"),
                DateTime.Now.ToString("s") + " " + message + Environment.NewLine);
        }
        catch
        {
        }
    }    internal bool Synthesize(string engine, string voice, int sid, string text, int rate, string outputPath, int timeoutMs)
    {
        lock (gate)
        {
            if (!Ensure()) return false;
            try
            {
                Trace("tts send engine=" + engine + " len=" + text.Length + " out=" + outputPath);
                input.WriteLine(Request(engine, voice, sid, text, rate, outputPath));
                input.Flush();
                var reader = Task.Run(() => output.ReadLine());
                if (!reader.Wait(timeoutMs))
                {
                    Fail();
                    return false;
                }
                string answer = reader.Result;
                Trace("tts answer " + (answer == null ? "null" : answer.Substring(0, Math.Min(40, answer.Length))));
                if (answer == null)
                {
                    Fail();
                    return false;
                }
                return answer.StartsWith("OK", StringComparison.Ordinal) && File.Exists(outputPath);
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is ObjectDisposedException ||
                      ex is InvalidOperationException || ex is AggregateException)) throw;
                Fail();
                return false;
            }
        }
    }

    private bool Ensure()
    {
        return process != null && !process.HasExited || Start();
    }

    private bool Start()
    {
        try
        {
            var start = new ProcessStartInfo
            {
                FileName = python,
                WorkingDirectory = directory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                Arguments = "\"" + script + "\" \"" + directory + "\""
            };
            process = Process.Start(start);
            process.ErrorDataReceived += delegate { };
            process.BeginErrorReadLine();
            input = new StreamWriter(process.StandardInput.BaseStream, new UTF8Encoding(false));
            input.AutoFlush = true;
            output = new StreamReader(process.StandardOutput.BaseStream, new UTF8Encoding(false));
            return true;
        }
        catch (Exception ex)
        {
            if (!(ex is Win32Exception || ex is IOException || ex is InvalidOperationException)) throw;
            Fail();
            return false;
        }
    }

    private void Fail()
    {
        try { if (process != null && !process.HasExited) process.Kill(); }
        catch (InvalidOperationException) { }
        catch (Win32Exception) { }
        try { if (input != null) input.Dispose(); }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        try { if (output != null) output.Dispose(); }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        try { if (process != null) process.Dispose(); }
        catch (InvalidOperationException) { }
        input = null;
        output = null;
        process = null;
    }

    public void Dispose()
    {
        lock (gate) Fail();
    }

    private static string Request(string engine, string voice, int sid, string text, int rate, string outputPath)
    {
        var request = new StringBuilder();
        request.Append("{\"engine\":").Append(Quote(engine));
        request.Append(",\"voice\":").Append(Quote(voice == null ? "" : voice));
        request.Append(",\"sid\":").Append(sid.ToString());
        request.Append(",\"rate\":").Append(rate.ToString());
        request.Append(",\"text\":").Append(Quote(text));
        request.Append(",\"out\":").Append(Quote(outputPath)).Append('}');
        return request.ToString();
    }

    private static string Quote(string value)
    {
        var text = new StringBuilder("\"");
        foreach (char c in value)
        {
            switch (c)
            {
                case '"': text.Append("\\\""); break;
                case '\\': text.Append("\\\\"); break;
                case '\n': text.Append("\\n"); break;
                case '\r': text.Append("\\r"); break;
                case '\t': text.Append("\\t"); break;
                default:
                    if (c < ' ') text.Append("\\u").Append(((int)c).ToString("x4"));
                    else text.Append(c);
                    break;
            }
        }
        return text.Append('"').ToString();
    }
}
