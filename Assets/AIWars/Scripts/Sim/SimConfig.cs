using System;

namespace AIWars.Sim
{
    [Serializable]
    public class UnitStats
    {
        public int Cost;
        public float TrainTime;
        public float Hp;
        public float Damage;
        public float Range;
        public float Speed;
        public int Pop = 1;
        public float AttackCooldown = 1f;
        public float AggroRange;
    }

    [Serializable]
    public class BuildingStats
    {
        public int Cost;
        public float BuildTime;
        public float Hp;
        public int PopProvided;
        public float Damage;
        public float Range;
        public float AttackCooldown = 1f;
    }

    /// <summary>All tunables. Plain serializable class so a ScriptableObject can wrap it.</summary>
    [Serializable]
    public class SimConfig
    {
        public int Width = 16;
        public int Height = 16;
        public int BuildRadius = 2;
        public float StartGold = 150f;
        public float FarmIncomePerSecond = 2f;
        public int MaxQueue = 5;
        public float RpsBonus = 1.5f;
        public float StepSeconds = 0.1f;
        public int MaxEvents = 40;

        public BuildingStats TownHall = new BuildingStats { Cost = 0, BuildTime = 0, Hp = 1500, PopProvided = 6, Damage = 10, Range = 5, AttackCooldown = 1f };
        public BuildingStats Farm = new BuildingStats { Cost = 50, BuildTime = 10, Hp = 200 };   // yields FarmIncomePerSecond once complete
        public BuildingStats House = new BuildingStats { Cost = 60, BuildTime = 10, Hp = 250, PopProvided = 4 };
        public BuildingStats Barracks = new BuildingStats { Cost = 100, BuildTime = 20, Hp = 400 };

        public UnitStats Melee = new UnitStats { Cost = 40, TrainTime = 10, Hp = 60, Damage = 8, Range = 1f, Speed = 1.5f, Pop = 1, AggroRange = 2.5f };
        public UnitStats Archer = new UnitStats { Cost = 50, TrainTime = 12, Hp = 35, Damage = 7, Range = 4f, Speed = 1.5f, Pop = 1, AggroRange = 4f };
        public UnitStats Knight = new UnitStats { Cost = 120, TrainTime = 25, Hp = 150, Damage = 14, Range = 1f, Speed = 1.2f, Pop = 2, AggroRange = 2.5f };

        public BuildingStats GetBuilding(BuildingType t)
        {
            switch (t)
            {
                case BuildingType.TownHall: return TownHall;
                case BuildingType.Farm: return Farm;
                case BuildingType.House: return House;
                default: return Barracks;
            }
        }

        public UnitStats GetUnit(UnitType t)
        {
            switch (t)
            {
                case UnitType.Melee: return Melee;
                case UnitType.Archer: return Archer;
                default: return Knight;
            }
        }

        /// <summary>Rock-paper-scissors: Archer beats Melee, Melee beats Knight, Knight beats Archer.</summary>
        public float DamageMultiplier(UnitType attacker, UnitType defender)
        {
            if (attacker == UnitType.Archer && defender == UnitType.Melee) return RpsBonus;
            if (attacker == UnitType.Melee && defender == UnitType.Knight) return RpsBonus;
            if (attacker == UnitType.Knight && defender == UnitType.Archer) return RpsBonus;
            return 1f;
        }
    }
}
