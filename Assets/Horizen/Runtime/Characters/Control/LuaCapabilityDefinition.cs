using System;
using System.Text.RegularExpressions;
using Horizen.Characters.Construction;
using MoonSharp.Interpreter;
using static Horizen.Entities.LuaValues;

namespace Horizen.Characters.Control
{
    /// <summary>Portable, bounded parameters for native Lua-configured capabilities.</summary>
    internal sealed class LuaCapabilityDefinition
    {
        internal string Name, Kind, Facing, GroundedCondition;
        internal float Duration, InputScale, TurnLimit, MinimumSpeed, Deadzone, InputRotation, HorizontalScale, ForwardScale;
        internal bool Concurrent, AllowPosition, AllowRotation, FirstPerson, Gate, StopWhenConditionLost;
        internal int AnimatorIndex, AnimatorInt;
        internal float AnimatorFloat;

        internal static LuaCapabilityDefinition Parse(string kind, Table options)
        {
            float NumberOr(string key, float fallback, float min, float max)
            {
                var value = options.Get(key);
                var number = value.IsNil() ? fallback : Number(value);
                if (number < min || number > max) throw new ArgumentException("Invalid custom capability parameter: " + key);
                return number;
            }
            bool Flag(string key, bool fallback) => options.Get(key).IsNil() ? fallback : Boolean(options.Get(key));
            var result = new LuaCapabilityDefinition { Kind = kind, Name = String(options.Get("name")) };
            if (!Regex.IsMatch(result.Name, @"\ALua/[A-Za-z][A-Za-z0-9_/-]{0,95}\z")) throw new ArgumentException("Custom capability names must begin with Lua/.");
            switch (kind)
            {
                case "ability":
                    CharacterReconfiguration.Keys(options, "name", "duration", "concurrent", "allowPosition", "allowRotation", "animatorIndex", "animatorInt", "animatorFloat", "gate", "grounded", "minimumSpeed", "stopWhenConditionLost");
                    result.Duration = NumberOr("duration", 0, 0, 3600);
                    result.Gate = Flag("gate", true);
                    result.GroundedCondition = options.Get("grounded").IsNil() ? "any" : String(options.Get("grounded"));
                    if (result.GroundedCondition != "any" && result.GroundedCondition != "grounded" && result.GroundedCondition != "airborne") throw new ArgumentException("Invalid grounded condition.");
                    result.MinimumSpeed = NumberOr("minimumSpeed", 0, 0, 1000);
                    result.StopWhenConditionLost = Flag("stopWhenConditionLost", false);
                    result.Concurrent = Flag("concurrent", true);
                    result.AllowPosition = Flag("allowPosition", true);
                    result.AllowRotation = Flag("allowRotation", true);
                    var index = NumberOr("animatorIndex", -1, -1, 4096);
                    var data = NumberOr("animatorInt", 0, -1000000, 1000000);
                    if (Math.Truncate(index) != index || Math.Truncate(data) != data) throw new ArgumentException("Expected integer Animator parameters.");
                    result.AnimatorIndex = (int)index;
                    result.AnimatorInt = (int)data;
                    result.AnimatorFloat = NumberOr("animatorFloat", 0, -10000, 10000);
                    break;
                case "effect":
                    CharacterReconfiguration.Keys(options, "name", "duration");
                    result.Duration = NumberOr("duration", 0, 0, 3600);
                    break;
                case "movement":
                    CharacterReconfiguration.Keys(options, "name", "firstPerson", "inputScale", "turnLimit", "facing", "deadzone", "inputRotation", "horizontalScale", "forwardScale");
                    result.FirstPerson = Flag("firstPerson", false);
                    result.InputScale = NumberOr("inputScale", 1, 0, 1);
                    result.TurnLimit = NumberOr("turnLimit", 180, 0, 180);
                    result.Deadzone = NumberOr("deadzone", 0, 0, 0.95f);
                    result.InputRotation = NumberOr("inputRotation", 0, -180, 180);
                    result.HorizontalScale = NumberOr("horizontalScale", 1, -1, 1);
                    result.ForwardScale = NumberOr("forwardScale", 1, -1, 1);
                    result.Facing = options.Get("facing").IsNil() ? "camera" : String(options.Get("facing"));
                    if (result.Facing != "camera" && result.Facing != "input" && result.Facing != "fixed") throw new ArgumentException("Invalid movement facing mode.");
                    break;
                default: throw new ArgumentException("Unknown capability kind.");
            }
            return result;
        }

        internal DynValue ToLua(Script script)
        {
            var value = new Table(script);
            value.Set("name", DynValue.NewString(Name));
            if (Kind != "movement") value.Set("duration", DynValue.NewNumber(Duration));
            if (Kind == "ability")
            {
                value.Set("gate", DynValue.NewBoolean(Gate));
                value.Set("grounded", DynValue.NewString(GroundedCondition));
                value.Set("minimumSpeed", DynValue.NewNumber(MinimumSpeed));
                value.Set("stopWhenConditionLost", DynValue.NewBoolean(StopWhenConditionLost));
                value.Set("concurrent", DynValue.NewBoolean(Concurrent));
                value.Set("allowPosition", DynValue.NewBoolean(AllowPosition));
                value.Set("allowRotation", DynValue.NewBoolean(AllowRotation));
                value.Set("animatorIndex", DynValue.NewNumber(AnimatorIndex));
                value.Set("animatorInt", DynValue.NewNumber(AnimatorInt));
                value.Set("animatorFloat", DynValue.NewNumber(AnimatorFloat));
            }
            if (Kind == "movement")
            {
                value.Set("firstPerson", DynValue.NewBoolean(FirstPerson));
                value.Set("inputScale", DynValue.NewNumber(InputScale));
                value.Set("turnLimit", DynValue.NewNumber(TurnLimit));
                value.Set("facing", DynValue.NewString(Facing));
                value.Set("deadzone", DynValue.NewNumber(Deadzone));
                value.Set("inputRotation", DynValue.NewNumber(InputRotation));
                value.Set("horizontalScale", DynValue.NewNumber(HorizontalScale));
                value.Set("forwardScale", DynValue.NewNumber(ForwardScale));
            }
            return DynValue.NewTable(value);
        }
    }
}
