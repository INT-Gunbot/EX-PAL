"""Synthesize a local Mandarin reply with the Kokoro Yunxi voice."""

from pathlib import Path
import sys

import sherpa_onnx


def main():
    args = sys.argv[1:]
    model, text_file, output, rate = args[:4]
    sid = int(args[4]) if len(args) > 4 else 50
    model = Path(model)
    config = sherpa_onnx.OfflineTtsConfig(
        model=sherpa_onnx.OfflineTtsModelConfig(
            kokoro=sherpa_onnx.OfflineTtsKokoroModelConfig(
                model=str(model / "model.int8.onnx"),
                voices=str(model / "voices.bin"),
                tokens=str(model / "tokens.txt"),
                lexicon=",".join(str(model / name) for name in ("lexicon-us-en.txt", "lexicon-zh.txt")),
            ),
            num_threads=4,
            provider="cpu",
        ),
        rule_fsts=",".join(str(model / name) for name in ("date-zh.fst", "phone-zh.fst", "number-zh.fst")),
        max_num_sentences=1,
    )
    if not config.validate():
        raise ValueError("Kokoro model files are incomplete")
    engine = sherpa_onnx.OfflineTts(config)
    text = Path(text_file).read_text(encoding="utf-8")
    audio = engine.generate(text, sid=sid, speed=1.075 ** int(rate))
    if len(audio.samples) == 0 or not sherpa_onnx.write_wave(output, audio.samples, audio.sample_rate):
        raise RuntimeError("Kokoro did not produce speech")


if __name__ == "__main__":
    main()
