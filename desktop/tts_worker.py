"""Persistent local TTS worker: models load once, then one request per line.

Protocol: each stdin line is JSON {engine, sid, rate, text, out}.
Each request answers with a single line: "OK" or "ERR <message>" on stdout.
"""

import json
import sherpa_onnx
import shutil
import subprocess
import sys
import threading
import wave
from pathlib import Path

VOICE_DIR = Path(sys.argv[1])


class Edge:
    def __init__(self):
        self.ffmpeg = shutil.which("ffmpeg")

    def speak(self, text, voice, rate, out):
        import asyncio
        import edge_tts

        percent = int(round((1.075 ** int(rate or 0) - 1) * 100))
        if self.ffmpeg is None:
            raise FileNotFoundError("FFmpeg was not found. Install FFmpeg and add it to PATH.")
        mp3 = Path(out).with_suffix(".mp3")
        try:
            async def run():
                await edge_tts.Communicate(text, voice, rate="%+d%%" % percent).save(str(mp3))
            asyncio.run(run())
            subprocess.run([self.ffmpeg, "-y", "-loglevel", "error", "-i", str(mp3),
                            "-ar", "24000", "-ac", "1", "-c:a", "pcm_s16le", str(out)], check=True)
        finally:
            mp3.unlink(missing_ok=True)



class Kokoro:
    def __init__(self):
        self.model_dir = VOICE_DIR / "kokoro"
        self.engine = None

    def ensure(self):
        if self.engine is None:
            m = self.model_dir
            config = sherpa_onnx.OfflineTtsConfig(
                model=sherpa_onnx.OfflineTtsModelConfig(
                    kokoro=sherpa_onnx.OfflineTtsKokoroModelConfig(
                        model=str(m / "model.int8.onnx"),
                        voices=str(m / "voices.bin"),
                        tokens=str(m / "tokens.txt"),
                        lexicon=",".join(str(m / name) for name in ("lexicon-us-en.txt", "lexicon-zh.txt")),
                    ),
                    num_threads=4,
                    provider="cpu",
                ),
                rule_fsts=",".join(str(m / name) for name in ("date-zh.fst", "phone-zh.fst", "number-zh.fst")),
                max_num_sentences=1,
            )
            if not config.validate():
                raise ValueError("Kokoro model files are incomplete")
            self.engine = sherpa_onnx.OfflineTts(config)
        return self.engine

    def speak(self, text, sid, rate, out):
        audio = self.ensure().generate(text, sid=int(sid or 50), speed=1.075 ** int(rate or 0))
        if len(audio.samples) == 0 or not sherpa_onnx.write_wave(str(out), audio.samples, audio.sample_rate):
            raise RuntimeError("Kokoro did not produce speech")


class Piper:
    def __init__(self, model, config):
        self.model = Path(model)
        self.config = Path(config)
        self.voice = None

    def speak(self, text, rate, out):
        if self.voice is None:
            from piper import PiperVoice
            self.voice = PiperVoice.load(str(self.model), config_path=str(self.config))
        from piper import SynthesisConfig
        length = 1.0 / (1.075 ** int(rate or 0))
        with wave.open(str(out), "wb") as wav:
            self.voice.synthesize_wav(text, wav, syn_config=SynthesisConfig(length_scale=length))


OUT_LOCK = threading.Lock()


def _run_edge(edge, request):
    try:
        edge.speak(request["text"], request.get("voice") or "zh-CN-YunyangNeural", request.get("rate", 0), request["out"])
        with OUT_LOCK:
            print("OK", flush=True)
    except Exception as exc:
        with OUT_LOCK:
            print("ERR " + str(exc).replace("\n", " ")[:300], flush=True)


def main():
    sys.stdin.reconfigure(encoding="utf-8")
    sys.stdout.reconfigure(encoding="utf-8")
    kokoro = Kokoro()
    edge = Edge()
    piper_huayan = Piper(VOICE_DIR / "huayan" / "zh_CN-huayan-medium.onnx",
                         VOICE_DIR / "huayan" / "zh_CN-huayan-medium.onnx.json")
    for line in sys.stdin:
        line = line.strip()
        if not line:
            continue
        try:
            request = json.loads(line)
            engine = request["engine"]
            text = request["text"]
            out = request["out"]
            rate = request.get("rate", 0)
            if engine == "warmup":
                kokoro.ensure()
            elif engine == "kokoro":
                kokoro.speak(text, request.get("sid"), rate, out)
            elif engine == "edge":
                threading.Thread(target=_run_edge, args=(edge, request), daemon=True).start()
                continue
            elif engine == "piper-huayan":
                piper_huayan.speak(text, rate, out)
            else:
                raise ValueError("unknown engine " + engine)
            print("OK", flush=True)
        except Exception as exc:
            print("ERR " + str(exc).replace("\n", " ")[:300], flush=True)


if __name__ == "__main__":
    main()
