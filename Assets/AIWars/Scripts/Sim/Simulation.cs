using System;
using System.Collections.Generic;

namespace AIWars.Sim
{
    /// <summary>
    /// Deterministic, engine-independent game state. Advance with Step(dt); act with Apply(player, command).
    /// Rendering code only reads from this class.
    /// </summary>
    public sealed class Simulation
    {
        public readonly SimConfig Config;
        public readonly int Width;
        public readonly int Height;
        public readonly PlayerState[] Players = new PlayerState[2];
        public readonly List<Building> Buildings = new List<Building>();
        public readonly List<Unit> Units = new List<Unit>();
        public readonly List<SimEvent> Events = new List<SimEvent>();
        /// <summary>Attacks that happened during the last Step. Cleared at the start of every Step.</summary>
        public readonly List<AttackEvent> AttackEvents = new List<AttackEvent>();

        public float Time { get; private set; }
        public int Tick { get; private set; }
        public int Winner { get; private set; } = -1;
        public bool IsOver => Winner >= 0;

        private readonly Dictionary<int, Building> _buildingById = new Dictionary<int, Building>();
        private readonly Dictionary<int, Unit> _unitById = new Dictionary<int, Unit>();
        private readonly int[] _buildingAt;          // building id per cell, -1 = empty
        private readonly bool[] _blocked;            // scratch for flow fields
        private readonly FlowField[] _toEnemy = new FlowField[2];
        private readonly bool[] _fieldDirty = { true, true };
        private readonly List<int> _sourceScratch = new List<int>();
        private readonly List<Unit> _deadUnits = new List<Unit>();
        private readonly List<Building> _deadBuildings = new List<Building>();
        private int _nextId = 1;
        private readonly Random _rng;

        public Simulation(SimConfig config, int seed = 0)
        {
            Config = config;
            Width = config.Width;
            Height = config.Height;
            _rng = new Random(seed);
            _buildingAt = new int[Width * Height];
            _blocked = new bool[Width * Height];
            for (int i = 0; i < _buildingAt.Length; i++) _buildingAt[i] = -1;
            _toEnemy[0] = new FlowField(Width, Height);
            _toEnemy[1] = new FlowField(Width, Height);

            Players[0] = new PlayerState { Id = 0, Name = "P1", Gold = config.StartGold };
            Players[1] = new PlayerState { Id = 1, Name = "P2", Gold = config.StartGold };

            SetupStart(0, new Cell(1, 1), new Cell(1, 3), new Cell(3, 1));
            SetupStart(1, new Cell(Width - 2, Height - 2), new Cell(Width - 2, Height - 4), new Cell(Width - 4, Height - 2));
            Log(-1, "Game start");
        }

        private void SetupStart(int player, Cell townHall, Cell farmA, Cell farmB)
        {
            var th = PlaceBuilding(player, BuildingType.TownHall, townHall, instant: true);
            Players[player].TownHallId = th.Id;
            PlaceBuilding(player, BuildingType.Farm, farmA, instant: true);
            PlaceBuilding(player, BuildingType.Farm, farmB, instant: true);
        }

        // ------------------------------------------------------------------ queries

        public Building GetBuilding(int id) => _buildingById.TryGetValue(id, out var b) ? b : null;
        public Unit GetUnit(int id) => _unitById.TryGetValue(id, out var u) ? u : null;
        public bool InBounds(int x, int z) => x >= 0 && z >= 0 && x < Width && z < Height;
        public Building BuildingAt(int x, int z) => InBounds(x, z) && _buildingAt[z * Width + x] >= 0 ? _buildingById[_buildingAt[z * Width + x]] : null;
        public bool IsCellBlocked(int x, int z) => !InBounds(x, z) || _buildingAt[z * Width + x] >= 0;
        public Building TownHall(int player) => GetBuilding(Players[player].TownHallId);

        public int PopulationCap(int player)
        {
            int cap = 0;
            foreach (var b in Buildings)
                if (b.Owner == player && b.IsComplete) cap += Config.GetBuilding(b.Type).PopProvided;
            return cap;
        }

        public int PopulationUsed(int player)
        {
            int used = 0;
            foreach (var u in Units) if (u.Owner == player) used += Config.GetUnit(u.Type).Pop;
            foreach (var b in Buildings)
                if (b.Owner == player) foreach (var o in b.Queue) used += Config.GetUnit(o.Unit).Pop;
            return used;
        }

        public float IncomePerSecond(int player)
        {
            float inc = 0f;
            foreach (var b in Buildings)
                if (b.Owner == player && b.Type == BuildingType.Farm && b.IsComplete) inc += Config.FarmIncomePerSecond;
            return inc;
        }

        public int CountUnits(int player, UnitType type)
        {
            int n = 0;
            foreach (var u in Units) if (u.Owner == player && u.Type == type) n++;
            return n;
        }

        public int CountQueued(int player, UnitType type)
        {
            int n = 0;
            foreach (var b in Buildings)
                if (b.Owner == player) foreach (var o in b.Queue) if (o.Unit == type) n++;
            return n;
        }

        public int CountBuildings(int player, BuildingType type, bool completedOnly = false)
        {
            int n = 0;
            foreach (var b in Buildings) if (b.Owner == player && b.Type == type && (!completedOnly || b.IsComplete)) n++;
            return n;
        }

        public bool CanBuild(int player, BuildingType type, Cell cell, out string reason)
        {
            reason = null;
            if (type == BuildingType.TownHall) { reason = "cannot build a town hall"; return false; }
            if (!InBounds(cell.X, cell.Z)) { reason = $"{cell} is outside the map"; return false; }
            if (IsCellBlocked(cell.X, cell.Z)) { reason = $"{cell} is occupied"; return false; }
            if (!HasAlliedBuildingNear(player, cell)) { reason = $"{cell} is not within {Config.BuildRadius} of an allied building"; return false; }
            int cost = Config.GetBuilding(type).Cost;
            if (Players[player].Gold < cost) { reason = $"need {cost} gold, have {(int)Players[player].Gold}"; return false; }
            return true;
        }

        public bool IsLegalBuildCell(int player, Cell cell)
        {
            return InBounds(cell.X, cell.Z) && !IsCellBlocked(cell.X, cell.Z) && HasAlliedBuildingNear(player, cell);
        }

        public List<Cell> LegalBuildCells(int player)
        {
            var list = new List<Cell>();
            for (int z = 0; z < Height; z++)
                for (int x = 0; x < Width; x++)
                {
                    var c = new Cell(x, z);
                    if (!IsCellBlocked(x, z) && HasAlliedBuildingNear(player, c)) list.Add(c);
                }
            return list;
        }

        private bool HasAlliedBuildingNear(int player, Cell cell)
        {
            foreach (var b in Buildings)
                if (b.Owner == player && Cell.Chebyshev(b.Cell, cell) <= Config.BuildRadius) return true;
            return false;
        }

        /// <summary>Path distance from a cell to the nearest enemy building for the given player (inf if unreachable).</summary>
        public float DistanceToEnemy(int player, Cell cell)
        {
            EnsureField(player);
            if (!InBounds(cell.X, cell.Z)) return float.PositiveInfinity;
            return _toEnemy[player].Dist[cell.Z * Width + cell.X];
        }

        // ------------------------------------------------------------------ commands

        public CommandResult Apply(int player, SimCommand cmd)
        {
            if (IsOver) return CommandResult.Fail("game is over");
            switch (cmd.Type)
            {
                case CommandType.Idle:
                    return CommandResult.Success("idle");
                case CommandType.Build:
                    return ApplyBuild(player, cmd);
                case CommandType.Train:
                    return ApplyTrain(player, cmd);
                default:
                    return CommandResult.Fail("unknown command");
            }
        }

        private CommandResult ApplyBuild(int player, SimCommand cmd)
        {
            var cell = new Cell(cmd.X, cmd.Z);
            if (!CanBuild(player, cmd.Building, cell, out var reason)) return CommandResult.Fail(reason);
            Players[player].Gold -= Config.GetBuilding(cmd.Building).Cost;
            var b = PlaceBuilding(player, cmd.Building, cell, instant: false);
            Log(player, $"{Players[player].Name} started {cmd.Building} #{b.Id} at {cell}");
            return CommandResult.Success($"building {cmd.Building} #{b.Id} at {cell}");
        }

        private CommandResult ApplyTrain(int player, SimCommand cmd)
        {
            var stats = Config.GetUnit(cmd.Unit);
            const BuildingType wantType = BuildingType.Barracks;

            Building target = null;
            if (cmd.BuildingId >= 0)
            {
                target = GetBuilding(cmd.BuildingId);
                if (target == null || target.Owner != player) return CommandResult.Fail($"building #{cmd.BuildingId} is not yours");
                if (target.Type != wantType) return CommandResult.Fail($"{cmd.Unit} must be trained at a {wantType}");
                if (!target.IsComplete) return CommandResult.Fail($"building #{cmd.BuildingId} is still under construction");
                if (target.Queue.Count >= Config.MaxQueue) return CommandResult.Fail($"queue at #{cmd.BuildingId} is full");
            }
            else
            {
                int best = int.MaxValue;
                foreach (var b in Buildings)
                {
                    if (b.Owner != player || b.Type != wantType || !b.IsComplete) continue;
                    if (b.Queue.Count < best && b.Queue.Count < Config.MaxQueue) { best = b.Queue.Count; target = b; }
                }
                if (target == null)
                    return CommandResult.Fail("no completed barracks with a free queue slot");
            }

            if (Players[player].Gold < stats.Cost) return CommandResult.Fail($"need {stats.Cost} gold, have {(int)Players[player].Gold}");
            if (PopulationUsed(player) + stats.Pop > PopulationCap(player)) return CommandResult.Fail($"population cap reached ({PopulationUsed(player)}/{PopulationCap(player)}), build a house");

            Players[player].Gold -= stats.Cost;
            target.Queue.Add(new TrainOrder { Unit = cmd.Unit, Remaining = stats.TrainTime });
            return CommandResult.Success($"training {cmd.Unit} at #{target.Id} (queue {target.Queue.Count})");
        }

        // ------------------------------------------------------------------ stepping

        public void Step(float dt)
        {
            AttackEvents.Clear();
            if (IsOver) return;

            StepEconomy(dt);
            StepConstruction(dt);
            StepTraining(dt);
            StepUnits(dt);
            StepBuildingAttacks(dt);
            Cleanup();
            CheckWin();

            Time += dt;
            Tick++;
        }

        private void StepEconomy(float dt)
        {
            for (int p = 0; p < 2; p++) Players[p].Gold += IncomePerSecond(p) * dt;
        }

        private void StepConstruction(float dt)
        {
            foreach (var b in Buildings)
            {
                if (b.IsComplete) continue;
                b.BuildRemaining -= dt;
                // HP rises with progress (starts at 10%), so a finished building is at full health unless it was hit.
                if (b.BuildTotal > 0f) b.Hp = Math.Min(b.MaxHp, b.Hp + b.MaxHp * 0.9f * (dt / b.BuildTotal));
                if (b.BuildRemaining <= 0f)
                {
                    b.BuildRemaining = 0f;
                    Log(b.Owner, $"{Players[b.Owner].Name} completed {b.Type} #{b.Id} at {b.Cell}");
                }
            }
        }

        private void StepTraining(float dt)
        {
            foreach (var b in Buildings)
            {
                if (b.Queue.Count == 0 || !b.IsComplete) continue;
                var order = b.Queue[0];
                order.Remaining -= dt;
                if (order.Remaining > 0f) continue;
                if (!TryFindSpawnCell(b, out var spawn)) continue; // boxed in: wait
                b.Queue.RemoveAt(0);
                var u = SpawnUnit(b.Owner, order.Unit, spawn.X + 0.5f, spawn.Z + 0.5f);
                Log(b.Owner, $"{Players[b.Owner].Name} trained {u.Type} #{u.Id}");
            }
        }

        private bool TryFindSpawnCell(Building b, out Cell cell)
        {
            EnsureField(b.Owner);
            var field = _toEnemy[b.Owner];
            cell = default;
            float best = float.PositiveInfinity;
            bool found = false;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0) continue;
                    int x = b.Cell.X + dx, z = b.Cell.Z + dz;
                    if (IsCellBlocked(x, z)) continue;
                    float d = field.Dist[z * Width + x];
                    if (float.IsInfinity(d)) d = 1000f + dx + dz; // still usable, just no route yet
                    if (d < best) { best = d; cell = new Cell(x, z); found = true; }
                }
            return found;
        }

        private void StepUnits(float dt)
        {
            foreach (var u in Units)
            {
                if (u.AttackCooldown > 0f) u.AttackCooldown -= dt;
                StepSoldier(u, dt);
            }
        }


        private void StepSoldier(Unit u, float dt)
        {
            var stats = Config.GetUnit(u.Type);
            u.TargetUnitId = -1;
            u.TargetBuildingId = -1;

            // 1. enemy unit in attack range -> attack
            var enemyUnit = NearestEnemyUnit(u, stats.AggroRange, out float enemyUnitDist);
            if (enemyUnit != null && enemyUnitDist <= stats.Range)
            {
                u.TargetUnitId = enemyUnit.Id;
                u.State = UnitState.Attacking;
                if (u.AttackCooldown <= 0f)
                {
                    DealDamage(u, enemyUnit, stats);
                    u.AttackCooldown = stats.AttackCooldown;
                }
                return;
            }

            // 2. enemy building in attack range -> attack
            var enemyBuilding = NearestEnemyBuildingInRange(u, stats.Range);
            if (enemyBuilding != null)
            {
                u.TargetBuildingId = enemyBuilding.Id;
                u.State = UnitState.Attacking;
                if (u.AttackCooldown <= 0f)
                {
                    DealDamage(u, enemyBuilding, stats);
                    u.AttackCooldown = stats.AttackCooldown;
                }
                return;
            }

            // 3. enemy unit within aggro range -> step straight toward it, but only with a clear line to it.
            //    Chasing through a wall just pins the unit against the building, so in that case keep marching.
            if (enemyUnit != null && HasClearLine(u.X, u.Z, enemyUnit.X, enemyUnit.Z))
            {
                u.TargetUnitId = enemyUnit.Id;
                float beforeX = u.X, beforeZ = u.Z;
                MoveTowardsBlocked(u, enemyUnit.X, enemyUnit.Z, stats.Speed * dt);
                if (Sq(u.X - beforeX, u.Z - beforeZ) > 1e-8f)
                {
                    u.State = UnitState.Moving;
                    return;
                }
            }

            // 4. follow flow field toward nearest enemy building
            EnsureField(u.Owner);
            var field = _toEnemy[u.Owner];
            var c = u.Cell;
            int ci = c.Z * Width + c.X;
            int parent = field.Parent[ci];
            if (parent < 0)
            {
                // either standing on an unreachable cell or boxed in
                u.State = UnitState.Idle;
                return;
            }
            int px = parent % Width, pz = parent / Width;
            if (_buildingAt[parent] >= 0)
            {
                // The next cell is an enemy building we are not in range of yet. This happens when the building is a
                // diagonal neighbour and we sit in the far corner of our cell (e.g. after sliding along a wall).
                // Close the gap instead of idling; step 2 attacks as soon as the range check passes.
                var target = _buildingById[_buildingAt[parent]];
                u.TargetBuildingId = target.Id;
                u.State = UnitState.Moving;
                MoveTowardsBlocked(u, target.CenterX, target.CenterZ, stats.Speed * dt);
                return;
            }
            u.State = UnitState.Moving;
            MoveTowards(u, px + 0.5f, pz + 0.5f, stats.Speed * dt);
        }

        private Unit NearestEnemyUnit(Unit u, float maxRange, out float dist)
        {
            Unit best = null;
            float bestD = float.PositiveInfinity;
            foreach (var o in Units)
            {
                if (o.Owner == u.Owner || o.Hp <= 0f) continue;
                float d = (float)Math.Sqrt(Sq(o.X - u.X, o.Z - u.Z));
                if (d <= maxRange && d < bestD) { bestD = d; best = o; }
            }
            dist = bestD;
            return best;
        }

        private Building NearestEnemyBuildingInRange(Unit u, float range)
        {
            Building best = null;
            float bestD = float.PositiveInfinity;
            foreach (var b in Buildings)
            {
                if (b.Owner == u.Owner || b.Hp <= 0f) continue;
                float d = DistanceToCell(u.X, u.Z, b.Cell);
                if (d <= range && d < bestD) { bestD = d; best = b; }
            }
            return best;
        }

        /// <summary>True when the straight segment between two points crosses no building cell.</summary>
        private bool HasClearLine(float x0, float z0, float x1, float z1)
        {
            float dx = x1 - x0, dz = z1 - z0;
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            int samples = Math.Max(1, (int)Math.Ceiling(len / 0.25f));
            for (int i = 1; i < samples; i++)
            {
                float t = i / (float)samples;
                if (IsCellBlocked((int)Math.Floor(x0 + dx * t), (int)Math.Floor(z0 + dz * t))) return false;
            }
            return true;
        }

        /// <summary>Distance from a point to the nearest point of a cell's square.</summary>
        public static float DistanceToCell(float x, float z, Cell c)
        {
            float cx = Clamp(x, c.X, c.X + 1f);
            float cz = Clamp(z, c.Z, c.Z + 1f);
            return (float)Math.Sqrt(Sq(x - cx, z - cz));
        }

        private void DealDamage(Unit attacker, Unit target, UnitStats stats)
        {
            float dmg = stats.Damage * Config.DamageMultiplier(attacker.Type, target.Type);
            target.Hp -= dmg;
            AttackEvents.Add(new AttackEvent { AttackerOwner = attacker.Owner, FromX = attacker.X, FromZ = attacker.Z, ToX = target.X, ToZ = target.Z, Ranged = stats.Range > 1.5f });
            if (target.Hp <= 0f) Log(attacker.Owner, $"{Players[attacker.Owner].Name} {attacker.Type} killed {Players[target.Owner].Name} {target.Type}");
        }

        private void DealDamage(Unit attacker, Building target, UnitStats stats)
        {
            target.Hp -= stats.Damage;
            AttackEvents.Add(new AttackEvent { AttackerOwner = attacker.Owner, FromX = attacker.X, FromZ = attacker.Z, ToX = target.CenterX, ToZ = target.CenterZ, Ranged = stats.Range > 1.5f });
            if (target.Hp <= 0f) Log(attacker.Owner, $"{Players[attacker.Owner].Name} destroyed {Players[target.Owner].Name} {target.Type} #{target.Id} at {target.Cell}");
        }

        private void StepBuildingAttacks(float dt)
        {
            foreach (var b in Buildings)
            {
                var stats = Config.GetBuilding(b.Type);
                if (stats.Damage <= 0f || !b.IsComplete) continue;
                if (b.AttackCooldown > 0f) { b.AttackCooldown -= dt; continue; }
                Unit best = null;
                float bestD = float.PositiveInfinity;
                foreach (var u in Units)
                {
                    if (u.Owner == b.Owner || u.Hp <= 0f) continue;
                    float d = DistanceToCell(u.X, u.Z, b.Cell);
                    if (d <= stats.Range && d < bestD) { bestD = d; best = u; }
                }
                if (best == null) continue;
                best.Hp -= stats.Damage;
                b.AttackCooldown = stats.AttackCooldown;
                AttackEvents.Add(new AttackEvent { AttackerOwner = b.Owner, FromX = b.CenterX, FromZ = b.CenterZ, ToX = best.X, ToZ = best.Z, Ranged = true });
                if (best.Hp <= 0f) Log(b.Owner, $"{Players[b.Owner].Name} {b.Type} killed {Players[best.Owner].Name} {best.Type}");
            }
        }

        private void Cleanup()
        {
            _deadUnits.Clear();
            foreach (var u in Units) if (u.Hp <= 0f) _deadUnits.Add(u);
            foreach (var u in _deadUnits)
            {
                Units.Remove(u);
                _unitById.Remove(u.Id);
            }

            _deadBuildings.Clear();
            foreach (var b in Buildings) if (b.Hp <= 0f) _deadBuildings.Add(b);
            foreach (var b in _deadBuildings)
            {
                _buildingAt[b.Cell.Z * Width + b.Cell.X] = -1;
                Buildings.Remove(b);
                _buildingById.Remove(b.Id);
                _fieldDirty[0] = _fieldDirty[1] = true;
            }
        }

        private void CheckWin()
        {
            bool th0 = TownHall(0) != null;
            bool th1 = TownHall(1) != null;
            if (th0 && th1) return;
            if (!th0 && !th1) Winner = 2; // draw (both destroyed in the same step)
            else Winner = th0 ? 0 : 1;
            Log(-1, Winner == 2 ? "Draw!" : $"{Players[Winner].Name} wins!");
        }

        // ------------------------------------------------------------------ helpers

        private Building PlaceBuilding(int owner, BuildingType type, Cell cell, bool instant)
        {
            var stats = Config.GetBuilding(type);
            var b = new Building
            {
                Id = _nextId++,
                Owner = owner,
                Type = type,
                Cell = cell,
                MaxHp = stats.Hp,
                Hp = instant ? stats.Hp : Math.Max(1f, stats.Hp * 0.1f),
                BuildTotal = stats.BuildTime,
                BuildRemaining = instant ? 0f : stats.BuildTime,
            };
            Buildings.Add(b);
            _buildingById[b.Id] = b;
            _buildingAt[cell.Z * Width + cell.X] = b.Id;
            _fieldDirty[0] = _fieldDirty[1] = true;
            return b;
        }

        private Unit SpawnUnit(int owner, UnitType type, float x, float z)
        {
            var stats = Config.GetUnit(type);
            var u = new Unit { Id = _nextId++, Owner = owner, Type = type, X = x, Z = z, Hp = stats.Hp, MaxHp = stats.Hp, State = UnitState.Idle };
            Units.Add(u);
            _unitById[u.Id] = u;
            return u;
        }

        private void EnsureField(int player)
        {
            if (!_fieldDirty[player]) return;
            _sourceScratch.Clear();
            for (int i = 0; i < _blocked.Length; i++) _blocked[i] = _buildingAt[i] >= 0;
            foreach (var b in Buildings)
                if (b.Owner != player) _sourceScratch.Add(b.Cell.Z * Width + b.Cell.X);
            _toEnemy[player].Compute(_blocked, _sourceScratch);
            _fieldDirty[player] = false;
        }

        /// <summary>Returns true when the target was reached this step.</summary>
        private static bool MoveTowards(Unit u, float tx, float tz, float maxStep)
        {
            float dx = tx - u.X, dz = tz - u.Z;
            float d = (float)Math.Sqrt(dx * dx + dz * dz);
            if (d <= maxStep || d < 1e-4f) { u.X = tx; u.Z = tz; return true; }
            u.X += dx / d * maxStep;
            u.Z += dz / d * maxStep;
            return false;
        }

        /// <summary>Straight-line move that refuses to enter a building cell.</summary>
        private void MoveTowardsBlocked(Unit u, float tx, float tz, float maxStep)
        {
            float dx = tx - u.X, dz = tz - u.Z;
            float d = (float)Math.Sqrt(dx * dx + dz * dz);
            if (d < 1e-4f) return;
            float step = Math.Min(maxStep, d);
            float nx = u.X + dx / d * step, nz = u.Z + dz / d * step;
            if (!IsCellBlocked((int)Math.Floor(nx), (int)Math.Floor(nz))) { u.X = nx; u.Z = nz; return; }
            // slide along one axis
            if (!IsCellBlocked((int)Math.Floor(nx), (int)Math.Floor(u.Z))) { u.X = nx; return; }
            if (!IsCellBlocked((int)Math.Floor(u.X), (int)Math.Floor(nz))) { u.Z = nz; }
        }


        private void Log(int player, string text)
        {
            Events.Add(new SimEvent { Time = Time, Player = player, Text = text });
            if (Events.Count > Config.MaxEvents) Events.RemoveAt(0);
        }

        private static float Sq(float dx, float dz) => dx * dx + dz * dz;
        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}
