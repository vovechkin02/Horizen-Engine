using System;
using System.Collections.Generic;
using System.Linq;
using MoonSharp.Interpreter;
using UnityEngine;
using UnityEngine.UIElements;
using static Horizen.Entities.LuaValues;
using static Horizen.Presentation.PresentationResources;

namespace Horizen.Presentation.UI
{
    /// <summary>Allowlisted UI controls and native typed event adapters.</summary>
    internal static class UiControls
    {
        internal static VisualElement Create(string type, Table options)
        {
            Keys(options, "name", "text", "value", "min", "max", "choices", "style", "class", "enabled", "multiline", "password", "tooltip", "readOnly", "items");
            VisualElement element = type switch
            {
                "panel" => new VisualElement(), "label" => new Label(), "button" => new Button(),
                "textField" => new TextField { maxLength = 4096, multiline = OptionalBool(options, "multiline", false), isPasswordField = OptionalBool(options, "password", false) },
                "integerField" => new IntegerField(), "doubleField" => new DoubleField(),
                "radio" => new RadioButton(), "radioGroup" => new RadioButtonGroup(),
                "vector2Field" => new Vector2Field(), "vector3Field" => new Vector3Field(),
                "minMaxSlider" => new MinMaxSlider("", Optional(options, "min", 0, -1000000, 1000000), Optional(options, "max", 1, -1000000, 1000000), Optional(options, "min", 0, -1000000, 1000000), Optional(options, "max", 1, -1000000, 1000000)), "floatField" => new FloatField(), "toggle" => new Toggle(),
                "slider" => new Slider(Optional(options, "min", 0, -1000000, 1000000), Optional(options, "max", 1, -1000000, 1000000)),
                "sliderInt" => new SliderInt(options.Get("min").IsNil() ? 0 : Int(options.Get("min"), -1000000, 1000000), options.Get("max").IsNil() ? 100 : Int(options.Get("max"), -1000000, 1000000)),
                "progress" => new ProgressBar { lowValue = Optional(options, "min", 0, -1000000, 1000000), highValue = Optional(options, "max", 100, -1000000, 1000000) },
                "tree" => new TreeView { selectionType = SelectionType.Single, fixedItemHeight = 24 },
                "scroll" => new ScrollView(), "list" => new ListView { selectionType = SelectionType.Single }, "foldout" => new Foldout(), "dropdown" => new DropdownField(), "image" => new Image(),
                _ => throw new ScriptRuntimeException("Unknown UI control: " + type)
            };
            if (element is Slider slider && slider.lowValue >= slider.highValue || element is SliderInt integer && integer.lowValue >= integer.highValue || element is ProgressBar progress && progress.lowValue >= progress.highValue || element is MinMaxSlider range && range.lowLimit >= range.highLimit)
                throw new ScriptRuntimeException("UI control minimum must be below maximum.");
            if (!options.Get("name").IsNil()) element.name = String(options.Get("name"));
            if (!options.Get("text").IsNil()) SetText(element, Text(options.Get("text")));
            if (!options.Get("choices").IsNil()) SetChoices(element, Table(options.Get("choices")));
            if (!options.Get("items").IsNil())
            {
                if (!(element is TreeView tree)) throw new ScriptRuntimeException("items requires a tree.");
                UiTree.SetItems(tree, Table(options.Get("items")));
            }
            if (!options.Get("value").IsNil()) SetValue(element, options.Get("value"), false);
            if (!options.Get("class").IsNil()) element.AddToClassList(String(options.Get("class")));
            if (!options.Get("style").IsNil()) UiStyle.Apply(element, Table(options.Get("style")));
            if (!options.Get("tooltip").IsNil()) element.tooltip = Text(options.Get("tooltip"));
            if (!options.Get("readOnly").IsNil())
            {
                if (!(element is TextField input)) throw new ScriptRuntimeException("readOnly requires a textField.");
                input.isReadOnly = Boolean(options.Get("readOnly"));
            }
            element.SetEnabled(OptionalBool(options, "enabled", true));
            return element;
        }
        internal static void SetText(VisualElement element, string value)
        {
            switch (element)
            {
                case TextElement text: text.text = value; break;
                case Foldout foldout: foldout.text = value; break;
                case ProgressBar progress: progress.title = value; break;
                case BaseField<string> field: field.label = value; break;
                case BaseField<bool> boolean: boolean.label = value; break;
                case BaseField<int> integer: integer.label = value; break;
                case BaseField<float> number: number.label = value; break;
                case BaseField<double> number64: number64.label = value; break;
                case BaseField<Vector2> vector2: vector2.label = value; break;
                case BaseField<Vector3> vector3: vector3.label = value; break;
                default: throw new ScriptRuntimeException("Control does not support text.");
            }
        }
        internal static string GetText(VisualElement element) => element switch
        {
            TextElement text => text.text ?? "", Foldout foldout => foldout.text ?? "", ProgressBar progress => progress.title ?? "",
            BaseField<string> field => field.label ?? "", BaseField<bool> boolean => boolean.label ?? "", BaseField<int> integer => integer.label ?? "", BaseField<float> number => number.label ?? "", BaseField<double> number64 => number64.label ?? "", BaseField<Vector2> vector2 => vector2.label ?? "", BaseField<Vector3> vector3 => vector3.label ?? "",
            _ => throw new ScriptRuntimeException("Control does not support text.")
        };
        internal static void SetChoices(VisualElement element, Table table)
        {
            if (!(element is DropdownField) && !(element is ListView) && !(element is RadioButtonGroup) || table.MetaTable != null || table.Length < 1 || table.Length > 256 || table.Pairs.Count() != table.Length) throw new ScriptRuntimeException("Expected a dropdown/list and a dense list of 1–256 choices.");
            var choices = new List<string>();
            for (var i = 1; i <= table.Length; i++) choices.Add(Text(table.Get(i), 512));
            if (choices.Distinct(StringComparer.Ordinal).Count() != choices.Count) throw new ScriptRuntimeException("Dropdown choices must be unique.");
            if (element is DropdownField dropdown)
            {
                var selected = dropdown.value;
                dropdown.choices = choices;
                dropdown.SetValueWithoutNotify(choices.Contains(selected) ? selected : choices[0]);
            }
            else if (element is RadioButtonGroup radio)
            {
                radio.choices = choices;
                radio.SetValueWithoutNotify(0);
            }
            else if (element is ListView list)
            {
                list.makeItem = () => new Label();
                list.bindItem = (item, index) => ((Label)item).text = choices[index];
                list.itemsSource = choices;
                list.Rebuild();
                list.SetSelectionWithoutNotify(Array.Empty<int>());
            }
        }
        internal static void SetValue(VisualElement element, DynValue value, bool notify)
        {
            void Set<T>(INotifyValueChanged<T> field, T data) { if (notify) field.value = data; else field.SetValueWithoutNotify(data); }
            switch (element)
            {
                case TreeView tree: UiTree.Select(tree, value, notify); break;
                case ListView list:
                    var index = Int(value, 0, list.itemsSource?.Count ?? 0) - 1;
                    if (notify) { if (index < 0) list.ClearSelection(); else list.SetSelection(index); }
                    else list.SetSelectionWithoutNotify(index < 0 ? Array.Empty<int>() : new[] { index });
                    break;
                case DropdownField dropdown:
                    var choice = Text(value, 512); if (!dropdown.choices.Contains(choice)) throw new ScriptRuntimeException("Unknown dropdown choice."); Set(dropdown, choice); break;
                case INotifyValueChanged<string> text: Set(text, Text(value)); break;
                case INotifyValueChanged<bool> boolean: Set(boolean, Boolean(value)); break;
                case SliderInt sliderInt: Set(sliderInt, Int(value, sliderInt.lowValue, sliderInt.highValue)); break;
                case RadioButtonGroup radio: Set(radio, Int(value, 0, radio.choices.Count() - 1)); break;
                case INotifyValueChanged<int> integer: Set(integer, Int(value, int.MinValue, int.MaxValue)); break;
                case INotifyValueChanged<double> number64:
                    if (value.Type != DataType.Number || double.IsNaN(value.Number) || double.IsInfinity(value.Number)) throw new ScriptRuntimeException("Expected finite number.");
                    Set(number64, value.Number); break;
                case MinMaxSlider minMax:
                    var bounds = Vector2Value(value);
                    if (bounds.x < minMax.lowLimit || bounds.y > minMax.highLimit || bounds.x > bounds.y) throw new ScriptRuntimeException("Invalid slider interval.");
                    Set(minMax, bounds); break;
                case INotifyValueChanged<Vector2> vector2: Set(vector2, Vector2Value(value)); break;
                case INotifyValueChanged<Vector3> vector3: Set(vector3, Vector(value)); break;
                case Slider slider: Set(slider, Range(value, slider.lowValue, slider.highValue)); break;
                case ProgressBar progress: Set(progress, Range(value, progress.lowValue, progress.highValue)); break;
                case INotifyValueChanged<float> number: Set(number, Number(value)); break;
                default: throw new ScriptRuntimeException("Control has no value.");
            }
        }
        internal static DynValue GetValue(VisualElement element, Script script) => element switch
        {
            TreeView tree => DynValue.NewNumber(UiTree.Selection(tree)),
            ListView list => DynValue.NewNumber(list.selectedIndex + 1),
            INotifyValueChanged<string> text => DynValue.NewString(text.value ?? ""), INotifyValueChanged<bool> boolean => DynValue.NewBoolean(boolean.value),
            INotifyValueChanged<int> integer => DynValue.NewNumber(integer.value), INotifyValueChanged<float> number => DynValue.NewNumber(number.value),
            INotifyValueChanged<double> number64 => DynValue.NewNumber(number64.value),
            INotifyValueChanged<Vector2> vector2 => Vector2Value(script, vector2.value),
            INotifyValueChanged<Vector3> vector3 => Vector(script, vector3.value),
            _ => throw new ScriptRuntimeException("Control has no value.")
        };
        private static Vector2 Vector2Value(DynValue value)
        {
            var table = Table(value);
            Keys(table, "x", "y");
            return new Vector2(Number(table.Get("x")), Number(table.Get("y")));
        }
        private static DynValue Vector2Value(Script script, Vector2 value)
        {
            var table = new Table(script);
            table.Set("x", DynValue.NewNumber(value.x));
            table.Set("y", DynValue.NewNumber(value.y));
            return DynValue.NewTable(table);
        }
        internal static Action Listen(VisualElement element, string name, Action<DynValue> queue, Script script)
        {
            switch (name)
            {
                case "click":
                    if (element is Button button) { Action click = () => queue(DynValue.Nil); button.clicked += click; return () => button.clicked -= click; }
                    return Event<ClickEvent>(element, queue);
                case "focus": return Event<FocusInEvent>(element, queue);
                case "blur": return Event<FocusOutEvent>(element, queue);
                case "pointerDown": return Event<PointerDownEvent>(element, queue);
                case "pointerUp": return Event<PointerUpEvent>(element, queue);
                case "pointerEnter": return Event<PointerEnterEvent>(element, queue);
                case "pointerLeave": return Event<PointerLeaveEvent>(element, queue);
                case "keyDown": return Event<KeyDownEvent>(element, queue);
                case "keyUp": return Event<KeyUpEvent>(element, queue);
                case "pointerDownDetail": return Detail<PointerDownEvent>(element, evt => Pointer(script, evt), queue);
                case "pointerUpDetail": return Detail<PointerUpEvent>(element, evt => Pointer(script, evt), queue);
                case "pointerMoveDetail": return Detail<PointerMoveEvent>(element, evt => Pointer(script, evt), queue);
                case "keyDownDetail": return Detail<KeyDownEvent>(element, evt => Key(script, evt), queue);
                case "keyUpDetail": return Detail<KeyUpEvent>(element, evt => Key(script, evt), queue);
                case "change":
                    if (element is TreeView tree)
                    {
                        Action<IEnumerable<object>> selection = _ => queue(DynValue.NewNumber(UiTree.Selection(tree)));
                        tree.selectionChanged += selection;
                        return () => tree.selectionChanged -= selection;
                    }
                    if (element is ListView list)
                    {
                        Action<IEnumerable<object>> selection = _ => queue(DynValue.NewNumber(list.selectedIndex + 1));
                        list.selectionChanged += selection;
                        return () => list.selectionChanged -= selection;
                    }
                    if (element is INotifyValueChanged<string>) return Change<string>(element, value => DynValue.NewString(value ?? ""), queue);
                    if (element is INotifyValueChanged<bool>) return Change<bool>(element, DynValue.NewBoolean, queue);
                    if (element is INotifyValueChanged<int>) return Change<int>(element, value => DynValue.NewNumber(value), queue);
                    if (element is INotifyValueChanged<float>) return Change<float>(element, value => DynValue.NewNumber(value), queue);
                    if (element is INotifyValueChanged<double>) return Change<double>(element, value => DynValue.NewNumber(value), queue);
                    if (element is INotifyValueChanged<Vector2>) return Change<Vector2>(element, value => Vector2Value(script, value), queue);
                    if (element is INotifyValueChanged<Vector3>) return Change<Vector3>(element, value => Vector(script, value), queue);
                    break;
            }
            throw new ScriptRuntimeException("Unsupported UI event for this control.");
        }
        private static DynValue Pointer(Script script, IPointerEvent evt)
        {
            var result = new Table(script);
            result.Set("x", DynValue.NewNumber(evt.localPosition.x));
            result.Set("y", DynValue.NewNumber(evt.localPosition.y));
            result.Set("pointerId", DynValue.NewNumber(evt.pointerId));
            result.Set("button", DynValue.NewNumber(evt.button));
            result.Set("pressedButtons", DynValue.NewNumber(evt.pressedButtons));
            result.Set("clickCount", DynValue.NewNumber(evt.clickCount));
            result.Set("modifiers", DynValue.NewString(evt.modifiers.ToString()));
            return DynValue.NewTable(result);
        }

        private static DynValue Key(Script script, IKeyboardEvent evt)
        {
            var result = new Table(script);
            result.Set("key", DynValue.NewString(evt.keyCode.ToString()));
            result.Set("modifiers", DynValue.NewString(evt.modifiers.ToString()));
            // Do not expose typed character contents, including password input.
            return DynValue.NewTable(result);
        }

        private static Action Detail<T>(VisualElement element, Func<T, DynValue> convert, Action<DynValue> queue) where T : EventBase<T>, new()
        {
            EventCallback<T> callback = evt => queue(convert(evt));
            element.RegisterCallback(callback);
            return () => element.UnregisterCallback(callback);
        }

        private static Action Event<T>(VisualElement element, Action<DynValue> queue) where T : EventBase<T>, new()
        {
            EventCallback<T> callback = evt => queue(DynValue.Nil);
            element.RegisterCallback(callback); return () => element.UnregisterCallback(callback);
        }
        private static Action Change<T>(VisualElement element, Func<T, DynValue> convert, Action<DynValue> queue)
        {
            EventCallback<ChangeEvent<T>> callback = evt => { if (evt.target == element) queue(convert(evt.newValue)); };
            element.RegisterCallback(callback); return () => element.UnregisterCallback(callback);
        }
    }
}
