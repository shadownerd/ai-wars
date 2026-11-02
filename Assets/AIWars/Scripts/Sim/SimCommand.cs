using System;

namespace AIWars.Sim
{
    public enum CommandType { Idle = 0, Build = 1, Train = 2 }

    /// <summary>
    /// One player action. Plain data so the human HUD, the test bot, the replay log
    /// and (later) the MCP bridge all feed the simulation the same way.
    /// </summary>
    [Serializable]
    public struct SimCommand
    {
        public CommandType Type;
        public BuildingType Building;
        public UnitType Unit;
        public int X;
        public int Z;
        public int BuildingId;   // optional train target; -1 = auto

        public static SimCommand Idle() => new SimCommand { Type = CommandType.Idle, BuildingId = -1 };
        public static SimCommand Build(BuildingType b, int x, int z) => new SimCommand { Type = CommandType.Build, Building = b, X = x, Z = z, BuildingId = -1 };
        public static SimCommand Train(UnitType u, int buildingId = -1) => new SimCommand { Type = CommandType.Train, Unit = u, BuildingId = buildingId };

        public override string ToString()
        {
            switch (Type)
            {
                case CommandType.Build: return $"build {Building} at ({X},{Z})";
                case CommandType.Train: return BuildingId >= 0 ? $"train {Unit} at #{BuildingId}" : $"train {Unit}";
                default: return "idle";
            }
        }
    }

    public struct CommandResult
    {
        public bool Ok;
        public string Message;
        public static CommandResult Success(string msg = "ok") => new CommandResult { Ok = true, Message = msg };
        public static CommandResult Fail(string msg) => new CommandResult { Ok = false, Message = msg };
    }
}
