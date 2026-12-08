"""Synthesize a Mandarin reply with a local Piper voice (offline)."""

from pathlib import Path
import sys
import wave

from piper import PiperVoice, SynthesisConfig


def main():
    model, config, text_file, output, rate = sys.argv[1:]
    voice = PiperVoice.load(model, config_path=config)
    text = Path(text_file).read_text(encoding="utf-8")
    length = 1.0 / (1.075 ** int(rate))
    with wave.open(output, "wb") as wav:
        voice.synthesize_wav(text, wav, syn_config=SynthesisConfig(length_scale=length))


if __name__ == "__main__":
    main()
