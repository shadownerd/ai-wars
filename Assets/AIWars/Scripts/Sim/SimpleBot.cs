using System;
using System.Collections.Generic;

namespace AIWars.Sim
{
    /// <summary>
    /// Deliberately simple scripted opponent for solo testing. It is not meant to be strong,
    /// only to apply pressure and exercise every rule. Decide() returns one command per call.
    /// </summary>
    public sealed class SimpleBot
    {
        public readonly int Player;
        private readonly Random _rng;
        private int _cycle;

        public SimpleBot(int player, int seed = 1)
        {
            Player = player;
            _rng = new Random(seed + player * 7919);
        }

        public SimCommand Decide(Simulation sim)
        {
            var cfg = sim.Config;
            int enemy = 1 - Player;
            float gold = sim.Players[Player].Gold;
            int farms = sim.CountBuildings(Player, BuildingType.Farm);
            int barracks = sim.CountBuildings(Player, BuildingType.Barracks);
            int completedBarracks = sim.CountBuildings(Player, BuildingType.Barracks, completedOnly: true);
            int popUsed = sim.PopulationUsed(Player);
            int popCap = sim.PopulationCap(Player);
            int housesPlanned = sim.CountBuildings(Player, BuildingType.House);

            // 2. population headroom
            if (popCap - popUsed <= 2 && gold >= cfg.House.Cost && housesPlanned < 6)
            {
                var cell = PickCell(sim, enemy, preferRear: true);
                if (cell.HasValue) return SimCommand.Build(BuildingType.House, cell.Value.X, cell.Value.Z);
            }

            // 3. economy up to 5 farms
            if (farms < 5 && gold >= cfg.Farm.Cost && (barracks >= 1 || farms < 3))
            {
                var cell = PickCell(sim, enemy, preferRear: true);
                if (cell.HasValue) return SimCommand.Build(BuildingType.Farm, cell.Value.X, cell.Value.Z);
            }

            // 4. first barracks, second one later
            if ((barracks == 0 && gold >= cfg.Barracks.Cost) || (barracks == 1 && farms >= 4 && gold >= cfg.Barracks.Cost + 60))
            {
                var cell = PickCell(sim, enemy, preferRear: false);
                if (cell.HasValue) return SimCommand.Build(BuildingType.Barracks, cell.Value.X, cell.Value.Z);
            }

            // 5. army: counter what the enemy has most of, otherwise cycle
            if (completedBarracks > 0 && popUsed < popCap)
            {
                int eMelee = sim.CountUnits(enemy, UnitType.Melee);
                int eArch = sim.CountUnits(enemy, UnitType.Archer);
                int eKnight = sim.CountUnits(enemy, UnitType.Knight);
                UnitType pick;
                if (eMelee >= eArch && eMelee >= eKnight && eMelee > 0) pick = UnitType.Archer;
                else if (eKnight >= eArch && eKnight > 0) pick = UnitType.Melee;
                else if (eArch > 0) pick = UnitType.Knight;
                else
                {
                    _cycle++;
                    pick = _cycle % 3 == 0 ? UnitType.Knight : (_cycle % 3 == 1 ? UnitType.Melee : UnitType.Archer);
                }
                if (gold >= cfg.GetUnit(pick).Cost) return SimCommand.Train(pick);
                if (gold >= cfg.Melee.Cost && pick != UnitType.Melee && gold < cfg.GetUnit(pick).Cost && _rng.Next(3) == 0) return SimCommand.Train(UnitType.Melee);
            }

            return SimCommand.Idle();
        }

        private Cell? PickCell(Simulation sim, int enemy, bool preferRear)
        {
            var cells = sim.LegalBuildCells(Player);
            if (cells.Count == 0) return null;
            var eth = sim.TownHall(enemy);
            var th = sim.TownHall(Player);
            if (eth == null || th == null) return cells[_rng.Next(cells.Count)];

            Cell best = cells[0];
            float bestScore = float.NegativeInfinity;
            foreach (var c in cells)
            {
                float dEnemy = Dist(c, eth.Cell);
                float dHome = Dist(c, th.Cell);
                // rear: far from enemy, near home. front: toward enemy but not past the middle of the map.
                float score = preferRear ? (dEnemy - dHome * 0.5f) : (-Math.Abs(dHome - 4f) - Math.Max(0f, 8f - dEnemy));
                score += (float)_rng.NextDouble() * 0.5f;
                if (score > bestScore) { bestScore = score; best = c; }
            }
            return best;
        }

        private static float Dist(Cell a, Cell b)
        {
            float dx = a.X - b.X, dz = a.Z - b.Z;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }
    }
}
