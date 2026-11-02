using System;
using System.Collections.Generic;
using System.Text;

namespace AIWars.Sim
{
    /// <summary>
    /// Parses the text command grammar used by agents (and the MCP server):
    ///   build farm 3 4        build barracks at (5,2)
    ///   train archer          train knight at 17      train melee #17
    ///   idle
    /// Case-insensitive; punctuation is ignored.
    /// </summary>
    public static class CommandParser
    {
        public const string Grammar =
            "build <farm|house|barracks> <x> <z>  |  train <melee|archer|knight> [barracksId]  |  idle";

        public static bool TryParse(string text, out SimCommand cmd, out string error)
        {
            cmd = SimCommand.Idle();
            error = null;
            if (string.IsNullOrWhiteSpace(text)) { error = "empty command"; return false; }

            var tokens = Tokenize(text);
            if (tokens.Count == 0) { error = "empty command"; return false; }
            string verb = tokens[0];

            switch (verb)
            {
                case "idle":
                case "wait":
                case "none":
                case "pass":
                    cmd = SimCommand.Idle();
                    return true;

                case "build":
                {
                    if (tokens.Count < 2) { error = "build needs a building type: " + Grammar; return false; }
                    if (!TryBuilding(tokens[1], out var b)) { error = $"unknown building '{tokens[1]}' (farm, house, barracks)"; return false; }
                    var nums = new List<int>();
                    for (int i = 2; i < tokens.Count; i++) if (int.TryParse(tokens[i], out int n)) nums.Add(n);
                    if (nums.Count < 2) { error = "build needs x and z, e.g. 'build farm 3 4'"; return false; }
                    cmd = SimCommand.Build(b, nums[0], nums[1]);
                    return true;
                }

                case "train":
                {
                    if (tokens.Count < 2) { error = "train needs a unit type: " + Grammar; return false; }
                    if (!TryUnit(tokens[1], out var u)) { error = $"unknown unit '{tokens[1]}' (melee, archer, knight)"; return false; }
                    int id = -1;
                    for (int i = 2; i < tokens.Count; i++) if (int.TryParse(tokens[i], out int n)) { id = n; break; }
                    cmd = SimCommand.Train(u, id);
                    return true;
                }

                default:
                    error = $"unknown command '{verb}'. Use: {Grammar}";
                    return false;
            }
        }

        private static bool TryBuilding(string s, out BuildingType b)
        {
            switch (s)
            {
                case "farm": case "farms": b = BuildingType.Farm; return true;
                case "house": case "houses": b = BuildingType.House; return true;
                case "barracks": case "barrack": b = BuildingType.Barracks; return true;
                default: b = BuildingType.Farm; return false;
            }
        }

        private static bool TryUnit(string s, out UnitType u)
        {
            switch (s)
            {
                case "melee": case "soldier": case "swordsman": case "infantry": u = UnitType.Melee; return true;
                case "archer": case "archers": case "ranged": u = UnitType.Archer; return true;
                case "knight": case "knights": case "heavy": case "cavalry": u = UnitType.Knight; return true;
                default: u = UnitType.Melee; return false;
            }
        }

        private static List<string> Tokenize(string text)
        {
            var list = new List<string>();
            var sb = new StringBuilder();
            foreach (char ch in text.ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(ch)) sb.Append(ch);
                else if (sb.Length > 0) { list.Add(sb.ToString()); sb.Clear(); }
            }
            if (sb.Length > 0) list.Add(sb.ToString());
            if (list.Count > 1 && list[1] == "a") list.RemoveAt(1); // "build a farm"
            list.Remove("at");
            return list;
        }
    }
}
