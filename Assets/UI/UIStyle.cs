using UnityEngine;
using UnityEngine.UIElements;

namespace SapTest {

// The look of the test UI in one place: a palette, the few metrics every row is
// built out of, and the helpers that undo the default theme's dressing.
//
// It exists because this UI is built in code rather than from a stylesheet. With
// nowhere to keep them, the same three colours end up written out again in every
// file that draws a control, and they drift apart the moment one of them is
// adjusted.

static class UIStyle
{
    // Palette

    // Two backgrounds: the window, and the panels controls sit on, one step
    // lighter so a group of them reads as a block rather than as more rows.
    public static readonly Color Background = new Color(0.105f, 0.105f, 0.125f);
    public static readonly Color Panel = new Color(0.155f, 0.160f, 0.185f);

    // A control is a dark box with a light border, lighter still while the
    // pointer is on it. Darker than the panel, the way an input usually is:
    // something to put a value into rather than something raised off the surface.
    public static readonly Color Control = new Color(0.095f, 0.100f, 0.120f);
    public static readonly Color ControlBorder = new Color(0.290f, 0.300f, 0.350f);
    public static readonly Color ControlHover = new Color(0.450f, 0.470f, 0.550f);

    // Whatever part of a control shows its value: a bar's fill, a toggle that is
    // on. The brighter one is for while it is being worked.
    public static readonly Color Accent = new Color(0.200f, 0.400f, 0.520f);
    public static readonly Color AccentBright = new Color(0.270f, 0.530f, 0.680f);

    // A control while it is being typed into. Light, so the theme's selection
    // highlight, which is drawn over the text rather than behind it, still leaves
    // the value plainly readable.
    public static readonly Color Edit = new Color(0.820f, 0.840f, 0.870f);
    public static readonly Color EditText = new Color(0.100f, 0.110f, 0.130f);

    // Text: values, the captions beside them, the titles over them, and the hints
    // and diagnostics along the bottom of the eye's attention.
    public static readonly Color Value = new Color(0.870f, 0.890f, 0.930f);
    public static readonly Color Label = new Color(0.780f, 0.780f, 0.820f);
    public static readonly Color Title = new Color(0.620f, 0.660f, 0.740f);
    public static readonly Color Hint = new Color(0.500f, 0.500f, 0.550f);

    // The row of the step being heard: the accent, dimmed to where it can sit
    // behind a whole row without competing with the bars on it.
    public static readonly Color Playing = new Color(0.160f, 0.235f, 0.295f);

    // A scrollbar thumb. Dimmer than a control's border, which is a hairline: the
    // same value over an area that tall would be the brightest thing on screen.
    public static readonly Color Scrollbar = new Color(0.230f, 0.240f, 0.280f);

    // Metrics

    public const float FontSize = 11.0f;

    // Height of a control, and of the row one sits in. The row is taller by the
    // couple of pixels that keep two stacked rows of them from touching.
    public const float ControlHeight = 20.0f;
    public const float RowHeight = 24.0f;

    // Between two controls on a row, and around the inside of a panel.
    public const float Gap = 6.0f;
    public const float PanelPadding = 8.0f;

    public const float CornerRadius = 2.0f;
    public const float PanelRadius = 4.0f;

    // Element helpers

    // The default theme gives Label a top margin and vertical padding, and
    // Button, Toggle and the numeric fields a margin on every side. Everything
    // here is positioned by hand, so those defaults have to go: left over on a
    // Label they push the text out of line with the control it labels, and they
    // inflate every row by the same amount.
    public static T Bare<T>(T element) where T : VisualElement
    {
        SetMargin(element, 0.0f);
        if (element is Label) SetPadding(element, 0.0f);
        return element;
    }

    // Dresses an element as a control: a filled box with a hairline border and
    // just enough of a corner radius to read as one.
    public static void Box(VisualElement element, Color background)
    {
        element.style.backgroundColor = background;
        SetBorderWidth(element, 1.0f);
        SetBorderColor(element, ControlBorder);
        SetRadius(element, CornerRadius);
    }

    // A row of controls. Rows must not shrink: in a column taller than its
    // container, the default flex-shrink collapses them and the content overlaps.
    public static VisualElement Row()
    {
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.FlexStart;
        row.style.flexShrink = 0;
        return row;
    }

    public static void SetBorderWidth(VisualElement element, float width)
      => (element.style.borderLeftWidth, element.style.borderRightWidth,
          element.style.borderTopWidth, element.style.borderBottomWidth) =
         (width, width, width, width);

    public static void SetBorderColor(VisualElement element, Color color)
      => (element.style.borderLeftColor, element.style.borderRightColor,
          element.style.borderTopColor, element.style.borderBottomColor) =
         (color, color, color, color);

    public static void SetRadius(VisualElement element, float radius)
      => (element.style.borderTopLeftRadius, element.style.borderTopRightRadius,
          element.style.borderBottomLeftRadius, element.style.borderBottomRightRadius) =
         (radius, radius, radius, radius);

    public static void SetMargin(VisualElement element, float value)
      => (element.style.marginLeft, element.style.marginRight,
          element.style.marginTop, element.style.marginBottom) =
         (value, value, value, value);

    public static void SetPadding(VisualElement element, float value)
      => (element.style.paddingLeft, element.style.paddingRight,
          element.style.paddingTop, element.style.paddingBottom) =
         (value, value, value, value);
}

} // namespace SapTest
