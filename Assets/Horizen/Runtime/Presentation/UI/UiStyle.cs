using System;
using System.Globalization;
using MoonSharp.Interpreter;
using UnityEngine.UIElements;
using static Horizen.Presentation.PresentationResources;
using static Horizen.Entities.LuaValues;

namespace Horizen.Presentation.UI
{
    /// <summary>Explicit subset of UI Toolkit inline styles, using native layout.</summary>
    internal static class UiStyle
    {
        private static StyleLength LengthValue(DynValue value)
        {
            if (value.Type == DataType.String)
            {
                if (value.String == "auto") return new StyleLength(StyleKeyword.Auto);
                if (value.String.EndsWith("%", StringComparison.Ordinal) && float.TryParse(value.String.Substring(0, value.String.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var percent) && percent >= -1000 && percent <= 1000)
                    return new StyleLength(Length.Percent(percent));
                throw new ScriptRuntimeException("Expected pixels, percentage or auto.");
            }
            return new StyleLength(Range(value, -100000, 100000));
        }

        private static T EnumValue<T>(DynValue value) where T : struct, Enum
        {
            if (!Enum.TryParse<T>(String(value), true, out var result) || !Enum.IsDefined(typeof(T), result)) throw new ScriptRuntimeException("Invalid style enum.");
            return result;
        }

        internal static void Apply(VisualElement element, Table styles)
        {
            if (styles.MetaTable != null) throw new ScriptRuntimeException("Expected plain style table.");
            // Validate first on a disposable element so an invalid later property cannot partially change the target.
            var validation = new VisualElement();
            foreach (var entry in styles.Pairs) Set(validation.style, String(entry.Key), entry.Value);
            foreach (var entry in styles.Pairs) Set(element.style, String(entry.Key), entry.Value);
        }

        private static void Set(IStyle style, string key, DynValue value)
        {
            switch (key)
            {
                case "width": style.width = LengthValue(value); break;
                case "height": style.height = LengthValue(value); break;
                case "minWidth": style.minWidth = LengthValue(value); break;
                case "minHeight": style.minHeight = LengthValue(value); break;
                case "maxWidth": style.maxWidth = LengthValue(value); break;
                case "maxHeight": style.maxHeight = LengthValue(value); break;
                case "left": style.left = LengthValue(value); break;
                case "right": style.right = LengthValue(value); break;
                case "top": style.top = LengthValue(value); break;
                case "bottom": style.bottom = LengthValue(value); break;
                case "margin": style.marginLeft = style.marginRight = style.marginTop = style.marginBottom = LengthValue(value); break;
                case "marginLeft": style.marginLeft = LengthValue(value); break;
                case "marginRight": style.marginRight = LengthValue(value); break;
                case "marginTop": style.marginTop = LengthValue(value); break;
                case "marginBottom": style.marginBottom = LengthValue(value); break;
                case "padding": style.paddingLeft = style.paddingRight = style.paddingTop = style.paddingBottom = LengthValue(value); break;
                case "paddingLeft": style.paddingLeft = LengthValue(value); break;
                case "paddingRight": style.paddingRight = LengthValue(value); break;
                case "paddingTop": style.paddingTop = LengthValue(value); break;
                case "paddingBottom": style.paddingBottom = LengthValue(value); break;
                case "flexGrow": style.flexGrow = Range(value, 0, 1000); break;
                case "flexShrink": style.flexShrink = Range(value, 0, 1000); break;
                case "flexBasis": style.flexBasis = LengthValue(value); break;
                case "direction": style.flexDirection = EnumValue<FlexDirection>(value); break;
                case "wrap": style.flexWrap = EnumValue<Wrap>(value); break;
                case "alignItems": style.alignItems = EnumValue<Align>(value); break;
                case "alignContent": style.alignContent = EnumValue<Align>(value); break;
                case "alignSelf": style.alignSelf = EnumValue<Align>(value); break;
                case "justify": style.justifyContent = EnumValue<Justify>(value); break;
                case "position": style.position = EnumValue<Position>(value); break;
                case "display": style.display = EnumValue<DisplayStyle>(value); break;
                case "overflow": style.overflow = EnumValue<Overflow>(value); break;
                case "opacity": style.opacity = Range(value, 0, 1); break;
                case "fontSize": style.fontSize = Range(value, 1, 512); break;
                case "color": style.color = ParseColor(value); break;
                case "background": style.backgroundColor = ParseColor(value); break;
                case "borderColor": style.borderLeftColor = style.borderRightColor = style.borderTopColor = style.borderBottomColor = ParseColor(value); break;
                case "borderWidth": style.borderLeftWidth = style.borderRightWidth = style.borderTopWidth = style.borderBottomWidth = Range(value, 0, 128); break;
                case "radius": style.borderTopLeftRadius = style.borderTopRightRadius = style.borderBottomLeftRadius = style.borderBottomRightRadius = LengthValue(value); break;
                case "textAlign": style.unityTextAlign = EnumValue<UnityEngine.TextAnchor>(value); break;
                case "fontStyle": style.unityFontStyleAndWeight = EnumValue<UnityEngine.FontStyle>(value); break;
                case "visibility": style.visibility = EnumValue<Visibility>(value); break;
                case "textOverflow": style.textOverflow = EnumValue<TextOverflow>(value); break;
                case "letterSpacing": style.letterSpacing = LengthValue(value); break;
                case "wordSpacing": style.wordSpacing = LengthValue(value); break;
                case "borderTopLeftRadius": style.borderTopLeftRadius = LengthValue(value); break;
                case "borderTopRightRadius": style.borderTopRightRadius = LengthValue(value); break;
                case "borderBottomLeftRadius": style.borderBottomLeftRadius = LengthValue(value); break;
                case "borderBottomRightRadius": style.borderBottomRightRadius = LengthValue(value); break;
                case "whiteSpace": style.whiteSpace = EnumValue<WhiteSpace>(value); break;
                default: throw new ScriptRuntimeException("Unknown UI style: " + key);
            }
        }
    }
}
