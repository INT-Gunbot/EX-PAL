"""Synthesize a reply with Microsoft Edge online voices (Chinese / Japanese)."""

import asyncio
import os
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

import edge_tts

FFMPEG = shutil.which("ffmpeg")


def main():
    voice, text_file, output, rate = sys.argv[1:]
    text = Path(text_file).read_text(encoding="utf-8")
    percent = int(round((1.075 ** int(rate) - 1) * 100))
    mp3 = Path(output).with_suffix(".mp3")

    async def speak():
        await edge_tts.Communicate(text, voice, rate="%+d%%" % percent).save(str(mp3))

    asyncio.run(speak())
    if FFMPEG is None:
        raise FileNotFoundError("FFmpeg was not found. Install FFmpeg and add it to PATH.")
    subprocess.run([FFMPEG, "-y", "-loglevel", "error", "-i", str(mp3),
                    "-ar", "24000", "-ac", "1", "-c:a", "pcm_s16le", output], check=True)
    mp3.unlink(missing_ok=True)


if __name__ == "__main__":
    main()
