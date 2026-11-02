using System;
using System.Collections.Generic;

namespace AIWars.Sim
{
    public enum BotStyle { Balanced = 0, Rusher = 1, Boomer = 2, Turtle = 3 }

    /// <summary>Tunable knobs that turn one bot script into several opponents.</summary>
    public sealed class BotProfile
    {
        public BotStyle Style;
        public int FarmTarget;            // stop building farms at this many
        public int FarmsBeforeBarracks;   // economy first until this many farms (Rusher ignores)
        public int MaxBarracks;
        public int SecondBarracksAtFarms;
        public int HouseHeadroom;         // build a house when (cap - used) <= this
        public int MaxHouses;
        public float BarracksForward;     // 0 = rear, 1 = toward the enemy
        public float HouseForward;        // Turtle walls toward the enemy
        public float EconomyForward;
        public UnitType[] Cycle;
        public float DecisionInterval;
        public bool BarracksFirst;        // Rusher: barracks before farms

        public static BotProfile For(BotStyle style)
        {
            switch (style)
            {
                case BotStyle.Rusher:
                    return new BotProfile { Style = style, FarmTarget = 3, FarmsBeforeBarracks = 0, MaxBarracks = 2, SecondBarracksAtFarms = 3, HouseHeadroom = 2, MaxHouses = 5, BarracksForward = 0.85f, HouseForward = 0.1f, EconomyForward = 0.1f, Cycle = new[] { UnitType.Melee, UnitType.Melee, UnitType.Archer }, DecisionInterval = 0.8f, BarracksFirst = true };
                case BotStyle.Boomer:
                    return new BotProfile { Style = style, FarmTarget = 8, FarmsBeforeBarracks = 5, MaxBarracks = 3, SecondBarracksAtFarms = 6, HouseHeadroom = 3, MaxHouses = 8, BarracksForward = 0.35f, HouseForward = 0.1f, EconomyForward = 0.05f, Cycle = new[] { UnitType.Knight, UnitType.Archer, UnitType.Melee }, DecisionInterval = 1.0f };
                case BotStyle.Turtle:
                    return new BotProfile { Style = style, FarmTarget = 6, FarmsBeforeBarracks = 4, MaxBarracks = 2, SecondBarracksAtFarms = 5, HouseHeadroom = 4, MaxHouses = 12, BarracksForward = 0.15f, HouseForward = 0.9f, EconomyForward = 0.05f, Cycle = new[] { UnitType.Archer, UnitType.Archer, UnitType.Knight }, DecisionInterval = 1.0f };
                default:
                    return new BotProfile { Style = BotStyle.Balanced, FarmTarget = 5, FarmsBeforeBarracks = 3, MaxBarracks = 2, SecondBarracksAtFarms = 4, HouseHeadroom = 2, MaxHouses = 6, BarracksForward = 0.5f, HouseForward = 0.15f, EconomyForward = 0.1f, Cycle = new[] { UnitType.Melee, UnitType.Archer, UnitType.Knight }, DecisionInterval = 1.0f };
            }
        }
    }

    /// <summary>
    /// Scripted opponent. Deliberately simple and readable; the personalities exist so an agent
    /// has to learn strategy rather than memorise one script. Decide() returns one command per call.
    /// </summary>
    public sealed class SimpleBot
    {
        public readonly int Player;
        public readonly BotProfile Profile;
        private readonly Random _rng;
        private int _cycle;

        public SimpleBot(int player, BotStyle style = BotStyle.Balanced, int seed = 1)
        {
            Player = player;
            Profile = BotProfile.For(style);
            _rng = new Random(seed * 31 + player * 7919 + (int)style * 104729);
        }

        /// <summary>Seconds until the next decision, with a little jitter so games are not identical.</summary>
        public float NextInterval() => Profile.DecisionInterval * (0.8f + 0.4f * (float)_rng.NextDouble());

        public SimCommand Decide(Simulation sim)
        {
            var cfg = sim.Config;
            var p = Profile;
            int enemy = 1 - Player;
            float gold = sim.Players[Player].Gold;
            int farms = sim.CountBuildings(Player, BuildingType.Farm);
            int barracks = sim.CountBuildings(Player, BuildingType.Barracks);
            int completedBarracks = sim.CountBuildings(Player, BuildingType.Barracks, completedOnly: true);
            int houses = sim.CountBuildings(Player, BuildingType.House);
            int popUsed = sim.PopulationUsed(Player);
            int popCap = sim.PopulationCap(Player);

            // Rusher: barracks before anything else
            if (p.BarracksFirst && barracks == 0 && gold >= cfg.Barracks.Cost)
            {
                var cell = PickCell(sim, enemy, p.BarracksForward);
                if (cell.HasValue) return SimCommand.Build(BuildingType.Barracks, cell.Value.X, cell.Value.Z);
            }

            // population headroom
            if (popCap - popUsed <= p.HouseHeadroom && gold >= cfg.House.Cost && houses < p.MaxHouses)
            {
                var cell = PickCell(sim, enemy, p.HouseForward);
                if (cell.HasValue) return SimCommand.Build(BuildingType.House, cell.Value.X, cell.Value.Z);
            }

            // economy
            if (farms < p.FarmTarget && gold >= cfg.Farm.Cost && (barracks >= 1 || farms < p.FarmsBeforeBarracks))
            {
                var cell = PickCell(sim, enemy, p.EconomyForward);
                if (cell.HasValue) return SimCommand.Build(BuildingType.Farm, cell.Value.X, cell.Value.Z);
            }

            // barracks
            bool wantBarracks = (barracks == 0 && gold >= cfg.Barracks.Cost)
                             || (barracks >= 1 && barracks < p.MaxBarracks && farms >= p.SecondBarracksAtFarms && gold >= cfg.Barracks.Cost + 60);
            if (wantBarracks)
            {
                var cell = PickCell(sim, enemy, p.BarracksForward);
                if (cell.HasValue) return SimCommand.Build(BuildingType.Barracks, cell.Value.X, cell.Value.Z);
            }

            // army: counter what the enemy has most of, otherwise follow the personality's cycle
            if (completedBarracks > 0 && popUsed < popCap)
            {
                int eMelee = sim.CountUnits(enemy, UnitType.Melee);
                int eArch = sim.CountUnits(enemy, UnitType.Archer);
                int eKnight = sim.CountUnits(enemy, UnitType.Knight);
                UnitType pick;
                if (eMelee >= 3 && eMelee >= eArch && eMelee >= eKnight) pick = UnitType.Archer;
                else if (eKnight >= 2 && eKnight >= eArch) pick = UnitType.Melee;
                else if (eArch >= 3) pick = UnitType.Knight;
                else pick = p.Cycle[_cycle++ % p.Cycle.Length];
                if (gold >= cfg.GetUnit(pick).Cost) return SimCommand.Train(pick);
                if (gold >= cfg.Melee.Cost && pick == UnitType.Knight && _rng.Next(3) == 0) return SimCommand.Train(UnitType.Melee);
            }

            return SimCommand.Idle();
        }

        /// <param name="forward">0 = safest rear cell, 1 = as close to the enemy as the adjacency rule allows.</param>
        private Cell? PickCell(Simulation sim, int enemy, float forward)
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
                float rear = dEnemy - 0.5f * dHome;
                float front = -dEnemy - Math.Max(0f, dHome - 7f) * 2f; // forward, but do not wander across the whole map
                float score = (1f - forward) * rear + forward * front + (float)_rng.NextDouble() * 0.6f;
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
