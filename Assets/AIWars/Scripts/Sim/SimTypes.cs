using System;
using System.Collections.Generic;

namespace AIWars.Sim
{
    public enum BuildingType { TownHall = 0, Farm = 1, House = 2, Barracks = 3 }
    public enum UnitType { Melee = 0, Archer = 1, Knight = 2 }
    public enum UnitState { Idle, Moving, Attacking }

    [Serializable]
    public struct Cell : IEquatable<Cell>
    {
        public int X;
        public int Z;
        public Cell(int x, int z) { X = x; Z = z; }
        public bool Equals(Cell o) => X == o.X && Z == o.Z;
        public override bool Equals(object obj) => obj is Cell c && Equals(c);
        public override int GetHashCode() => X * 397 ^ Z;
        public override string ToString() => $"({X},{Z})";
        public static int Chebyshev(Cell a, Cell b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Z - b.Z));
    }

    public sealed class TrainOrder
    {
        public UnitType Unit;
        public float Remaining;
    }

    public sealed class Building
    {
        public int Id;
        public int Owner;
        public BuildingType Type;
        public Cell Cell;
        public float Hp;
        public float MaxHp;
        public float BuildRemaining;      // <= 0 when construction is complete
        public float BuildTotal;
        public float AttackCooldown;
        public readonly List<TrainOrder> Queue = new List<TrainOrder>();

        public bool IsComplete => BuildRemaining <= 0f;
        public float BuildProgress => BuildTotal <= 0f ? 1f : 1f - Math.Max(0f, BuildRemaining) / BuildTotal;
        public float CenterX => Cell.X + 0.5f;
        public float CenterZ => Cell.Z + 0.5f;
    }

    public sealed class Unit
    {
        public int Id;
        public int Owner;
        public UnitType Type;
        public float X;
        public float Z;
        public float Hp;
        public float MaxHp;
        public float AttackCooldown;
        public UnitState State;
        public int TargetUnitId = -1;      // for display only
        public int TargetBuildingId = -1;  // for display only

        public Cell Cell => new Cell((int)Math.Floor(X), (int)Math.Floor(Z));
    }

    public sealed class PlayerState
    {
        public int Id;
        public string Name;
        public float Gold;
        public int TownHallId = -1;
    }

    public struct SimEvent
    {
        public float Time;
        public int Player;   // -1 = neutral
        public string Text;
        public override string ToString() => $"[{Time:0}s] {Text}";
    }

    public struct AttackEvent
    {
        public int AttackerOwner;
        public float FromX, FromZ, ToX, ToZ;
        public bool Ranged;
    }
}
