#!/usr/bin/env python3
"""Summarise Runs/results.csv: per agent and per bot style, win rate, win times and trend.
Writes Runs/analysis.md and, if matplotlib is available, Runs/win_time_trend.png."""
import csv, os, sys, statistics
from collections import defaultdict

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Runs")
LEDGER = os.path.join(ROOT, "results.csv")

def load():
    if not os.path.exists(LEDGER):
        print("no results yet:", LEDGER); sys.exit(0)
    with open(LEDGER, newline="") as f:
        rows = list(csv.DictReader(f))
    rows = [r for r in rows if r.get("outcome") != "abandoned"]
    for r in rows:
        r["win_time"] = float(r["win_time_s"]) if r.get("win_time_s") else None
        r["game_time"] = float(r["game_time_s"] or 0)
        r["agent_id"] = r["agent"] or r["p1"]
    return rows

def fmt(x): return "-" if x is None else f"{x:.0f}s"

def summarise(rows):
    out = []
    by_agent = defaultdict(list)
    for r in rows: by_agent[r["agent_id"]].append(r)
    out.append("| agent | games | wins | win rate | best win | avg win | first-half avg | second-half avg | invalid cmds |")
    out.append("|---|---:|---:|---:|---:|---:|---:|---:|---:|")
    for agent, rs in sorted(by_agent.items()):
        wins = [r for r in rs if r["outcome"] == "p1_win"]
        wt = [r["win_time"] for r in wins if r["win_time"] is not None]
        half = len(rs) // 2
        def avg_win(sub):
            v = [r["win_time"] for r in sub if r["win_time"] is not None]
            return statistics.mean(v) if v else None
        inv = sum(int(r.get("invalid_agent_commands") or 0) for r in rs)
        out.append(f"| {agent} | {len(rs)} | {len(wins)} | {100*len(wins)/len(rs):.0f}% | {fmt(min(wt) if wt else None)} | "
                   f"{fmt(statistics.mean(wt) if wt else None)} | {fmt(avg_win(rs[:half]) if half else None)} | {fmt(avg_win(rs[half:]))} | {inv} |")
    out.append("")
    out.append("| agent | bot style | games | wins | avg win time |")
    out.append("|---|---|---:|---:|---:|")
    by_pair = defaultdict(list)
    for r in rows: by_pair[(r["agent_id"], r["bot_style"])].append(r)
    for (agent, style), rs in sorted(by_pair.items()):
        wt = [r["win_time"] for r in rs if r["win_time"] is not None]
        out.append(f"| {agent} | {style} | {len(rs)} | {len(wt)} | {fmt(statistics.mean(wt) if wt else None)} |")
    out.append("")
    out.append("Game by game (newest last):")
    out.append("")
    out.append("| # | started | agent | bot | outcome | game time | rounds |")
    out.append("|---:|---|---|---|---|---:|---:|")
    for i, r in enumerate(rows, 1):
        out.append(f"| {i} | {r['started_utc'][:19]} | {r['agent_id']} | {r['bot_style']} | {r['outcome']} | {r['game_time']:.0f}s | {r['rounds']} |")
    return "\n".join(out)

def chart(rows):
    try:
        import matplotlib; matplotlib.use("Agg")
        import matplotlib.pyplot as plt
    except Exception:
        return None
    by_agent = defaultdict(list)
    for r in rows:
        if r["agent"]: by_agent[r["agent"]].append(r)
    if not by_agent: return None
    fig, ax = plt.subplots(figsize=(9, 4.5))
    for agent, rs in by_agent.items():
        xs = list(range(1, len(rs) + 1))
        ys = [r["win_time"] if r["win_time"] is not None else None for r in rs]
        ax.plot([x for x, y in zip(xs, ys) if y is not None], [y for y in ys if y is not None], marker="o", label=f"{agent} wins")
        losses = [x for x, r in zip(xs, rs) if r["outcome"] != "p1_win"]
        if losses: ax.scatter(losses, [r["game_time"] for r in rs if r["outcome"] != "p1_win"], marker="x", label=f"{agent} losses")
    ax.set_xlabel("game #"); ax.set_ylabel("game time (s)"); ax.set_title("Time to win per game (lower is better)")
    ax.grid(alpha=0.3); ax.legend()
    path = os.path.join(ROOT, "win_time_trend.png")
    fig.tight_layout(); fig.savefig(path, dpi=150)
    return path

if __name__ == "__main__":
    rows = load()
    text = f"# AI Wars run analysis ({len(rows)} games)\n\n" + summarise(rows)
    print(text)
    with open(os.path.join(ROOT, "analysis.md"), "w") as f: f.write(text + "\n")
    p = chart(rows)
    print("\nwrote Runs/analysis.md" + (f" and {os.path.relpath(p)}" if p else " (no matplotlib, chart skipped)"))
