#!/usr/bin/env bash
# Run N unattended agent games with Claude Code against the Unity game.
# Unity must be in Play mode. Each game is a fresh `claude -p` session; memory/results persist via the MCP server.
#
# Usage: Tools/train.sh [games] [bot_style] [speed]
# Env:   MODEL=sonnet|opus|haiku   (default: your Claude Code default)
#        BUDGET=2.50               max USD per game (API billing only; ignored on subscription plans)
#        SEEDS="1 2 3"             rotated per game so comparisons are not pure noise (default 1 2 3)
set -euo pipefail
cd "$(dirname "$0")/.."
GAMES="${1:-5}"
STYLE="${2:-balanced}"
SPEED="${3:-6}"
SEEDS=(${SEEDS:-1 2 3})
CLAUDE="${CLAUDE_BIN:-claude}"

if ! curl -sf --max-time 3 http://127.0.0.1:7811/ >/dev/null; then
  echo "AI Wars MCP server not reachable on http://127.0.0.1:7811 — press Play in Unity first." >&2
  exit 1
fi

for i in $(seq 1 "$GAMES"); do
  SEED="${SEEDS[$(( (i-1) % ${#SEEDS[@]} ))]}"
  PROMPT="$(sed -e "s/bot_style: \"balanced\"/bot_style: \"$STYLE\"/" -e "s/speed: 4\`/speed: $SPEED\`, \`seed: $SEED\`/" Docs/AGENT_PROMPT.md)"
  echo "=== game $i / $GAMES  (bot: $STYLE, seed: $SEED, speed: ${SPEED}x) ==="
  ARGS=(-p "$PROMPT" --mcp-config Tools/mcp.json --strict-mcp-config --allowedTools "mcp__aiwars__*" --output-format text)
  [[ -n "${MODEL:-}" ]] && ARGS+=(--model "$MODEL")
  [[ -n "${BUDGET:-}" ]] && ARGS+=(--max-budget-usd "$BUDGET")
  "$CLAUDE" "${ARGS[@]}" | tail -n 25 || echo "claude exited with $?"
  echo "--- ledger:"; tail -n 1 Runs/results.csv || true
done
python3 Tools/analyze_runs.py | head -20 || true
