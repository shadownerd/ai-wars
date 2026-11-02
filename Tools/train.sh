#!/usr/bin/env bash
# Run N unattended agent games with Claude Code against the Unity game (Unity must be in Play mode).
# Usage: Tools/train.sh [games] [bot_style] [speed]
set -euo pipefail
cd "$(dirname "$0")/.."
GAMES="${1:-5}"
STYLE="${2:-balanced}"
SPEED="${3:-6}"
PROMPT="$(sed -e "s/bot_style: \"balanced\"/bot_style: \"$STYLE\"/" -e "s/speed: 4/speed: $SPEED/" Docs/AGENT_PROMPT.md)"
for i in $(seq 1 "$GAMES"); do
  echo "=== game $i / $GAMES (bot: $STYLE, speed: $SPEED) ==="
  claude -p "$PROMPT" --mcp-config Tools/mcp.json --allowedTools "mcp__aiwars__*" --max-turns 400 || echo "claude exited with $?"
  tail -n 1 Runs/results.csv || true
done
python3 Tools/analyze_runs.py || true
