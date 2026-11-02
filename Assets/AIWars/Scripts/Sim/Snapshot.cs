using System.Collections.Generic;
using System.Text;

namespace AIWars.Sim
{
    /// <summary>
    /// Builds the per-player observation. This text is exactly what an AI agent will receive each round,
    /// so the debug HUD shows it to validate that it is readable and sufficient.
    /// </summary>
    public static class Snapshot
    {
        public static string ToText(Simulation sim, int player, bool includeMap = true, bool includeLegalCells = true)
        {
            var cfg = sim.Config;
            int enemy = 1 - player;
            var me = sim.Players[player];
            var sb = new StringBuilder(2048);

            sb.Append("TIME ").Append((int)sim.Time).Append("s  TICK ").Append(sim.Tick);
            if (sim.IsOver) sb.Append("  GAME OVER: ").Append(sim.Winner == 2 ? "draw" : sim.Players[sim.Winner].Name + " wins");
            sb.AppendLine();

            var th = sim.TownHall(player);
            sb.Append("YOU (").Append(me.Name).Append("): gold ").Append((int)me.Gold)
              .Append(" | income ").Append(sim.IncomePerSecond(player).ToString("0.#")).Append("/s")
              .Append(" | pop ").Append(sim.PopulationUsed(player)).Append('/').Append(sim.PopulationCap(player));
            if (th != null) sb.Append(" | townhall ").Append((int)th.Hp).Append('/').Append((int)th.MaxHp).Append(" at ").Append(th.Cell);
            sb.AppendLine();

            sb.AppendLine("YOUR BUILDINGS:");
            foreach (var b in sim.Buildings)
            {
                if (b.Owner != player) continue;
                sb.Append("  #").Append(b.Id).Append(' ').Append(b.Type).Append(' ').Append(b.Cell)
                  .Append(" hp ").Append((int)b.Hp).Append('/').Append((int)b.MaxHp);
                if (!b.IsComplete) sb.Append(" UNDER CONSTRUCTION ").Append(b.BuildRemaining.ToString("0")).Append("s left");
                if (b.Queue.Count > 0)
                {
                    sb.Append(" queue [");
                    for (int i = 0; i < b.Queue.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        sb.Append(b.Queue[i].Unit);
                        if (i == 0) sb.Append(' ').Append(b.Queue[i].Remaining.ToString("0")).Append('s');
                    }
                    sb.Append(']');
                }
                sb.AppendLine();
            }

            sb.Append("YOUR UNITS: melee ").Append(sim.CountUnits(player, UnitType.Melee))
              .Append(" | archers ").Append(sim.CountUnits(player, UnitType.Archer))
              .Append(" | knights ").Append(sim.CountUnits(player, UnitType.Knight)).AppendLine();
            AppendSoldierList(sb, sim, player, "  ");

            var eth = sim.TownHall(enemy);
            sb.Append("ENEMY (").Append(sim.Players[enemy].Name).Append("): ");
            if (eth != null) sb.Append("townhall ").Append((int)eth.Hp).Append('/').Append((int)eth.MaxHp).Append(" at ").Append(eth.Cell);
            sb.Append(" | farms ").Append(sim.CountBuildings(enemy, BuildingType.Farm))
              .Append(" houses ").Append(sim.CountBuildings(enemy, BuildingType.House))
              .Append(" barracks ").Append(sim.CountBuildings(enemy, BuildingType.Barracks))
              .Append(" | melee ").Append(sim.CountUnits(enemy, UnitType.Melee))
              .Append(" archers ").Append(sim.CountUnits(enemy, UnitType.Archer))
              .Append(" knights ").Append(sim.CountUnits(enemy, UnitType.Knight)).AppendLine();
            sb.AppendLine("ENEMY BUILDINGS:");
            foreach (var b in sim.Buildings)
            {
                if (b.Owner != enemy) continue;
                sb.Append("  ").Append(b.Type).Append(' ').Append(b.Cell).Append(" hp ").Append((int)b.Hp).Append('/').Append((int)b.MaxHp);
                if (!b.IsComplete) sb.Append(" (building)");
                sb.AppendLine();
            }
            sb.AppendLine("ENEMY SOLDIERS:");
            AppendSoldierList(sb, sim, enemy, "  ");

            if (includeLegalCells)
            {
                var cells = sim.LegalBuildCells(player);
                sb.Append("LEGAL BUILD CELLS (").Append(cells.Count).Append("): ");
                for (int i = 0; i < cells.Count; i++)
                {
                    if (i > 0) sb.Append(' ');
                    sb.Append(cells[i]);
                }
                sb.AppendLine();
            }

            if (includeMap) AppendMap(sb, sim, player);

            sb.AppendLine("RECENT EVENTS:");
            int start = System.Math.Max(0, sim.Events.Count - 8);
            for (int i = start; i < sim.Events.Count; i++) sb.Append("  ").Append(sim.Events[i]).AppendLine();

            return sb.ToString();
        }

        private static void AppendSoldierList(StringBuilder sb, Simulation sim, int owner, string indent)
        {
            int n = 0;
            foreach (var u in sim.Units)
            {
                if (u.Owner != owner) continue;
                sb.Append(indent).Append(u.Type).Append(" (").Append(u.X.ToString("0.0")).Append(',').Append(u.Z.ToString("0.0")).Append(") hp ").Append((int)u.Hp);
                if (u.State == UnitState.Attacking) sb.Append(" attacking");
                sb.AppendLine();
                if (++n >= 30) { sb.Append(indent).AppendLine("..."); break; }
            }
            if (n == 0) sb.Append(indent).AppendLine("none");
        }

        /// <summary>
        /// ASCII map. x grows to the right, z grows upward (top row is z = Height-1).
        /// Upper case = yours, lower case = enemy. T townhall, F farm, H house, B barracks.
        /// '*' your soldiers, 'x' enemy soldiers, '.' empty.
        /// </summary>
        public static void AppendMap(StringBuilder sb, Simulation sim, int player)
        {
            int w = sim.Width, h = sim.Height;
            var grid = new char[w * h];
            for (int i = 0; i < grid.Length; i++) grid[i] = '.';
            foreach (var u in sim.Units)
            {
                var c = u.Cell;
                if (!sim.InBounds(c.X, c.Z)) continue;
                grid[c.Z * w + c.X] = u.Owner == player ? '*' : 'x';
            }
            foreach (var b in sim.Buildings)
            {
                char ch = b.Type == BuildingType.TownHall ? 'T' : b.Type == BuildingType.Farm ? 'F' : b.Type == BuildingType.House ? 'H' : 'B';
                if (b.Owner != player) ch = char.ToLowerInvariant(ch);
                grid[b.Cell.Z * w + b.Cell.X] = ch;
            }
            sb.AppendLine("MAP (x right, z up; UPPER = yours, lower = enemy; T townhall F farm H house B barracks, * your soldiers, x enemy soldiers):");
            for (int z = h - 1; z >= 0; z--)
            {
                sb.Append("  z").Append(z.ToString().PadLeft(2)).Append(' ');
                for (int x = 0; x < w; x++) sb.Append(grid[z * w + x]);
                sb.AppendLine();
            }
            sb.Append("      ");
            for (int x = 0; x < w; x++) sb.Append(x % 10);
            sb.AppendLine();
        }
    }
}
