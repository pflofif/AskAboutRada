#!/usr/bin/env bash
# Is the machine ready for a local model run? Prints the Ollama version, the loaded models and how much of each
# is in VRAM, GPU memory, and the processes holding it. Read-only: stops, unloads and pulls nothing.
#   bash .claude/skills/rada-long-run/scripts/gpu-check.sh

OLLAMA=${OLLAMA_HOST_URL:-http://localhost:11434}

version=$(curl -s -m 5 "$OLLAMA/api/version")
if [ -z "$version" ]; then
    echo "ollama: not answering at $OLLAMA (start it with 'ollama serve' in the background)"
else
    echo "ollama: $version"
    ps=$(curl -s -m 10 "$OLLAMA/api/ps")
    if [ -z "$ps" ]; then
        echo "ollama: /api/ps does not answer; a runner hung after sleep? stop only the 'ollama.exe runner' process"
    else
        python -I -X utf8 -c '
import json, sys
models = json.loads(sys.argv[1]).get("models", [])
if not models:
    print("loaded: none (the first call loads the model)")
for m in models:
    name, context = m.get("name"), m.get("context_length", "?")
    share = m["size_vram"] / m["size"] if m.get("size") else 0
    verdict = "OK, entirely in VRAM" if share >= 0.999 else "SLOW, part on CPU: about half the speed"
    print(f"loaded: {name} {share:.0%} in VRAM, context {context}: {verdict}")
' "$ps"
    fi
fi

if command -v nvidia-smi >/dev/null 2>&1; then
    echo "gpu: $(nvidia-smi --query-gpu=name,memory.used,memory.total,utilization.gpu --format=csv,noheader)"
    echo "gpu processes (games, launchers, browsers and overlays here cost VRAM; ask the user, never close them):"
    nvidia-smi --query-compute-apps=pid,process_name --format=csv,noheader 2>/dev/null \
        | grep -v -E 'SystemApps|ShellHost|Insufficient' | sed -E 's#, .*[\\/]#, #' | sed 's/^/  /'
else
    echo "gpu: nvidia-smi not found"
fi
