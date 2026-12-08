$ErrorActionPreference = 'Stop'
$voice = Join-Path $env:LOCALAPPDATA 'EX-PAL\voice'
$venv = Join-Path $voice '.venv'
$python = Join-Path $venv 'Scripts\python.exe'
New-Item -ItemType Directory -Path $voice -Force | Out-Null
if (!(Test-Path -LiteralPath $python)) {
    uv venv --python 3.12 $venv
    if ($LASTEXITCODE -ne 0) { throw 'Could not create the voice environment.' }
}
uv pip install --python $python sherpa-onnx==2.0.3 huggingface_hub==2.6.0
if ($LASTEXITCODE -ne 0) { throw 'Could not install voice dependencies.' }

$env:HF_HUB_DISABLE_TELEMETRY = '1'
@'
from pathlib import Path
import os
from huggingface_hub import snapshot_download

model = Path(os.environ["LOCALAPPDATA"]) / "EX-PAL" / "voice" / "kokoro"
snapshot_download(
    "csukuangfj/kokoro-int8-multi-lang-v1_0", revision="2a36069", local_dir=model,
    allow_patterns=["model.int8.onnx", "voices.bin", "tokens.txt", "LICENSE",
                    "lexicon-us-en.txt", "lexicon-zh.txt", "*.fst"],
)
'@ | & $python -
if ($LASTEXITCODE -ne 0) { throw 'Could not download the Kokoro model.' }
