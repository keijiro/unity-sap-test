using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

namespace SapTest {

// A numeric control in the style of a DAW's parameter box: the value reads out
// as text over a bar that fills as it rises, dragging up or down scrubs it, and
// a double click hands over to a text field for typing an exact value.
//
// A plain VisualElement rather than a BaseField<float> subclass. A field brings a
// label, a class hierarchy and the default theme's dressing along with it, all of
// which this control draws for itself; implementing INotifyValueChanged<float> is
// what keeps RegisterValueChangedCallback and SetValueWithoutNotify working the
// way the surrounding UI expects them to.
//
// Dragging is bounded by the range it was given, but typing is not: a range only
// describes where a parameter is useful, and a test UI has to be able to throw a
// value from well outside it at the synth.

sealed class ValueBar : VisualElement, INotifyValueChanged<float>
{
    // Value mapping

    // How a parameter relates to its bar and how it reads out.
    //
    // Curve is an exponent on the bar position, so a parameter whose interesting
    // values are all bunched up at the bottom of its range can still be dialled
    // in: an envelope time spends most of its travel under a tenth of a second
    // rather than resolving to nothing there. Scale and Unit are display only,
    // which is how a value held in seconds reads out in milliseconds.
    public readonly struct Range
    {
        public readonly float Low, High;
        public readonly float Curve;
        public readonly float Snap;  // Quantum a drag lands on, 0 to scrub freely
        public readonly float Scale; // Value to readout multiplier
        public readonly string Unit;
        public readonly int Digits;

        // Replaces the numeric readout entirely, for a value that is better read
        // as something other than a number. Typing still goes through the number.
        public readonly System.Func<float, string> Display;

        public Range(float low, float high, float curve = 1.0f, float snap = 0.0f,
                     float scale = 1.0f, string unit = null, int digits = 2,
                     System.Func<float, string> display = null)
          => (Low, High, Curve, Snap, Scale, Unit, Digits, Display) =
             (low, high, curve, snap, scale, unit, digits, display);

        // A range that straddles zero is drawn from where zero sits rather than
        // from the left edge, so the sign of the value is visible at a glance.
        public bool Bipolar => Low < 0.0f && High > 0.0f;

        // Bar position [0,1] to value.
        public float ToValue(float position)
        {
            if (!Bipolar)
                return Low + (High - Low) * Mathf.Pow(position, Curve);

            var signed = position * 2.0f - 1.0f;
            var depth = Mathf.Pow(Mathf.Abs(signed), Curve);
            return (signed < 0.0f ? Low : High) * depth;
        }

        // Value to bar position, clamped to the ends: a typed value from outside
        // the range simply fills or empties the bar.
        public float ToPosition(float value)
        {
            if (!Bipolar)
                return High == Low ? 0.0f
                  : Mathf.Pow(Mathf.Clamp01((value - Low) / (High - Low)), 1.0f / Curve);

            var depth = Mathf.Clamp01(value / (value < 0.0f ? Low : High));
            var signed = Mathf.Sign(value) * Mathf.Pow(depth, 1.0f / Curve);
            return (signed + 1.0f) * 0.5f;
        }

        public float Round(float value)
          => Snap > 0.0f ? Mathf.Round(value / Snap) * Snap : value;

        public string ToText(float value)
          => Display != null ? Display(value)
             : Unit == null ? ToNumber(value) : ToNumber(value) + " " + Unit;

        // The readout as it is typed: the same number without its unit, so an
        // edit starts from what was on screen.
        public string ToNumber(float value)
          => (value * Scale).ToString("F" + Digits, CultureInfo.InvariantCulture);

        public bool TryParse(string text, out float value)
        {
            value = 0.0f;

            // Invariant, to match the readout. A field that prints 0.50 and then
            // refuses to take it back would be worse than one that ignores the
            // machine's locale.
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture,
                                out var typed)) return false;

            value = typed / Scale;
            return true;
        }
    }

    // Range presets, one per shape of parameter this UI has.

    // A time in seconds, read out in milliseconds.
    public static Range Seconds(float high)
      => new Range(0.0f, high, curve: 3.0f, scale: 1000.0f, unit: "ms", digits: 0);

    // A bare amount, whatever it happens to mean.
    public static Range Amount(float high, float snap = 0.0f)
      => new Range(0.0f, high, snap: snap);

    // An amount that reads from zero in both directions.
    public static Range Signed(float extent) => new Range(-extent, extent);

    // A whole number, optionally read out as something other than its digits.
    public static Range Integer(float low, float high,
                                System.Func<float, string> display = null)
      => new Range(low, high, snap: 1.0f, digits: 0, display: display);

    // Construction

    // The caption sits outside the box, to the left. Pass null where a column
    // header already says what the value is.
    public ValueBar(string caption, in Range range)
    {
        _range = range;

        style.flexDirection = FlexDirection.Row;
        style.alignItems = Align.Center;
        style.height = UIStyle.ControlHeight;
        style.flexShrink = 0;

        if (!string.IsNullOrEmpty(caption)) Add(BuildCaption(caption));

        _box = new VisualElement();
        _box.style.width = BoxWidth;
        _box.style.height = UIStyle.ControlHeight;
        _box.style.flexShrink = 0;
        UIStyle.Box(_box, UIStyle.Control);

        // So the fill stays inside the rounded corners instead of squaring them
        // off again.
        _box.style.overflow = Overflow.Hidden;

        Add(_box);

        // Everything inside the box is stacked in the same place: the fill and
        // the readout are one control, not a row of two.
        _fill = new VisualElement();
        _fill.style.position = Position.Absolute;
        _fill.style.top = 0.0f;
        _fill.style.bottom = 0.0f;
        _fill.style.backgroundColor = UIStyle.Accent;
        _box.Add(_fill);

        _readout = new Label();
        Overlay(_readout);
        _readout.style.unityTextAlign = TextAnchor.MiddleCenter;
        _readout.style.fontSize = UIStyle.FontSize;
        _readout.style.color = UIStyle.Value;
        _box.Add(_readout);

        _input = BuildInput();
        _box.Add(_input);

        _box.RegisterCallback<PointerDownEvent>(OnPointerDown);
        _box.RegisterCallback<PointerMoveEvent>(OnPointerMove);
        _box.RegisterCallback<PointerUpEvent>(OnPointerUp);

        // Losing the capture, which a click outside the panel does, has to end
        // the drag as well, or the next pointer move picks it back up.
        _box.RegisterCallback<PointerCaptureOutEvent>(_ => _dragging = false);

        _box.RegisterCallback<PointerEnterEvent>(_ => SetHover(true));
        _box.RegisterCallback<PointerLeaveEvent>(_ => SetHover(false));

        UpdateBar();
    }

    static Label BuildCaption(string text)
    {
        var caption = new Label(text);
        UIStyle.SetMargin(caption, 0.0f);
        UIStyle.SetPadding(caption, 0.0f);
        caption.style.width = CaptionWidth;
        caption.style.flexShrink = 0;
        caption.style.height = UIStyle.ControlHeight;
        caption.style.fontSize = UIStyle.FontSize;
        caption.style.color = UIStyle.Label;
        caption.style.unityTextAlign = TextAnchor.MiddleLeft;
        return caption;
    }

    // The editor, kept around hidden rather than built on demand: it is one
    // element, and creating it on the double click would mean focusing an element
    // that has never been laid out.
    TextField BuildInput()
    {
        var input = new TextField();
        Overlay(input);
        input.style.display = DisplayStyle.None;
        input.style.fontSize = UIStyle.FontSize;
        input.style.color = UIStyle.Value;

        // The theme dresses the inner input element for a taller field: a border,
        // a background of its own and enough padding to push the text out of the
        // box.
        var inner = input.Q(TextField.textInputUssName);
        UIStyle.SetMargin(inner, 0.0f);
        UIStyle.SetPadding(inner, 0.0f);
        UIStyle.SetBorderWidth(inner, 0.0f);
        inner.style.backgroundColor = Color.clear;

        // The theme's selection colour is left as it is. It is only reachable as a
        // style, and the highlight is drawn over the text rather than behind it:
        // anything opaque there hides the value being edited instead of sitting
        // behind it.
        //
        // Alignment has to be set on the element the text actually lives in. The
        // theme aligns that one itself, and a rule of its own beats anything
        // inherited from the field above it, so the number would sit left of where
        // the readout it replaces was.
        foreach (var element in inner.Query<TextElement>().Build())
            element.style.unityTextAlign = TextAnchor.MiddleCenter;

        // The theme's minimum height is taller than this box, and a minimum wins
        // over the stretch that positioning it over the box asks for, which would
        // leave the text sitting low.
        input.style.minHeight = 0.0f;
        inner.style.minHeight = 0.0f;

        // Enter commits and Escape abandons. Taken on the way down, so both are
        // seen before the text engine gets to treat them as something to type.
        input.RegisterCallback<KeyDownEvent>(OnInputKeyDown, TrickleDown.TrickleDown);

        // Clicking away commits, which is also what catches the case of the key
        // handler above missing an Enter.
        input.RegisterCallback<FocusOutEvent>(_ => EndEdit(true));

        return input;
    }

    // Value

    public float value
    {
        get => _value;
        set
        {
            var previous = _value;
            if (previous == value) return;

            SetValueWithoutNotify(value);

            using var change = ChangeEvent<float>.GetPooled(previous, _value);
            change.target = this;
            SendEvent(change);
        }
    }

    // Snapping happens where a value is entered, not here: this is also how the
    // model pushes its own value back in, and rounding that would fight anything
    // that set the parameter from outside this control.
    public void SetValueWithoutNotify(float newValue)
    {
        _value = newValue;
        UpdateBar();
    }

    // Interaction

    void OnPointerDown(PointerDownEvent e)
    {
        if (e.button != 0 || _editing) return;

        // Double click detection of its own, rather than the event's clickCount:
        // only a second click that follows one which did not scrub counts, so a
        // quick pair of drags cannot open the editor by accident.
        if (e.timestamp - _clickTime < DoubleClickMilliseconds)
        {
            _clickTime = 0;
            BeginEdit();
            e.StopPropagation();
            return;
        }

        _dragging = true;
        _dragged = false;
        Anchor(e.position, e.shiftKey);

        _box.CapturePointer(e.pointerId);
        _fill.style.backgroundColor = UIStyle.AccentBright;

        e.StopPropagation();
    }

    void OnPointerMove(PointerMoveEvent e)
    {
        if (!_dragging) return;

        // Holding shift part way through a drag re-anchors it rather than jumping
        // the value: the coarse travel so far stays where it landed and the fine
        // travel carries on from there.
        if (e.shiftKey != _dragFine) Anchor(e.position, e.shiftKey);

        // Right is more, along the bar, and up is more, as it is on a fader. Both
        // axes count, so the value follows the hand whichever way it moves and a
        // diagonal drag is simply the sum of the two.
        //
        // Measured from where the drag was anchored rather than accumulated per
        // event, so a coarse pointer cannot drift.
        var offset = (Vector2)e.position - _dragOrigin;
        var travel = (offset.x - offset.y) / DragDistance;
        if (_dragFine) travel *= FineDragScale;

        if (offset.sqrMagnitude > DragThreshold * DragThreshold) _dragged = true;

        value = _range.Round(_range.ToValue(Mathf.Clamp01(_dragPosition + travel)));

        e.StopPropagation();
    }

    // Fixes the point the travel is measured from, and the bar position it counts
    // from, at the value the control is on now.
    void Anchor(Vector2 position, bool fine)
    {
        _dragFine = fine;
        _dragOrigin = position;
        _dragPosition = Mathf.Clamp01(_range.ToPosition(_value));
    }

    void OnPointerUp(PointerUpEvent e)
    {
        if (!_dragging) return;

        _dragging = false;
        _box.ReleasePointer(e.pointerId);
        _fill.style.backgroundColor = UIStyle.Accent;

        // A click that scrubbed nothing is a candidate first half of a double
        // click; one that moved the value is not.
        _clickTime = _dragged ? 0 : e.timestamp;

        e.StopPropagation();
    }

    void OnInputKeyDown(KeyDownEvent e)
    {
        if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
            EndEdit(true);
        else if (e.keyCode == KeyCode.Escape)
            EndEdit(false);
        else
            return;

        e.StopPropagation();
    }

    void BeginEdit()
    {
        _editing = true;

        // Before the field is shown, so there is no frame of whatever was typed
        // into it last.
        _input.SetValueWithoutNotify(_range.ToNumber(_value));
        _input.style.display = DisplayStyle.Flex;
        _readout.style.display = DisplayStyle.None;

        // The bar goes away for the duration, and the box turns over to dark on
        // light. It would otherwise be a selection highlight over a bar over a
        // dark box, with the value somewhere underneath all of it; this way an
        // open editor is unmistakable and the number in it is the clearest thing
        // on the row. The bar would be wrong anyway while it is being typed over.
        _fill.style.display = DisplayStyle.None;
        _box.style.backgroundColor = UIStyle.Edit;
        _input.style.color = UIStyle.EditText;

        // Focus has to wait for the element to be laid out, which it has not been
        // while it was hidden. Checked again on the way through, so an edit that
        // is over by then does not leave the keyboard on a hidden field.
        //
        // The value is put in again here as well as above: it is what the edit
        // starts from, so it has to be there when the field takes the keyboard,
        // and selected, so that typing replaces it while a click or an arrow key
        // keeps it to edit.
        _input.schedule.Execute(() =>
        {
            if (!_editing) return;

            _input.SetValueWithoutNotify(_range.ToNumber(_value));
            _input.Focus();
            _input.SelectAll();
        });
    }

    void EndEdit(bool commit)
    {
        if (!_editing) return;

        // Cleared first, because blurring the field sends the focus out that also
        // arrives here.
        _editing = false;

        _input.style.display = DisplayStyle.None;
        _readout.style.display = DisplayStyle.Flex;
        _fill.style.display = DisplayStyle.Flex;
        _box.style.backgroundColor = UIStyle.Control;
        _input.Blur();

        // A typed value is deliberately not clamped to the range, only snapped
        // the way a drag would be, so extremes can still be tried out.
        if (commit && _range.TryParse(_input.value, out var typed))
            value = _range.Round(typed);
    }

    // Appearance

    void UpdateBar()
    {
        var position = Mathf.Clamp01(_range.ToPosition(_value));

        // Zero is where a bipolar bar grows from, and it only sits in the middle
        // when the two ends are symmetric.
        var origin = _range.Bipolar ? Mathf.Clamp01(_range.ToPosition(0.0f)) : 0.0f;

        _fill.style.left = Length.Percent(Mathf.Min(position, origin) * 100.0f);
        _fill.style.width = Length.Percent(Mathf.Abs(position - origin) * 100.0f);

        _readout.text = _range.ToText(_value);
    }

    void SetHover(bool on)
      => UIStyle.SetBorderColor(_box, on ? UIStyle.ControlHover : UIStyle.ControlBorder);

    // Element helpers

    // Stacks an element over the whole box.
    static void Overlay(VisualElement element)
    {
        UIStyle.SetMargin(element, 0.0f);
        UIStyle.SetPadding(element, 0.0f);
        element.style.position = Position.Absolute;
        (element.style.left, element.style.right,
         element.style.top, element.style.bottom) = (0.0f, 0.0f, 0.0f, 0.0f);
    }

    // Metrics

    // Public, because the column headers above these controls have to line up
    // with the boxes they label.
    public const float BoxWidth = 64.0f;

    const float CaptionWidth = 56.0f;

    // Pointer travel, in pixels, that covers the whole range.
    const float DragDistance = 160.0f;

    const float FineDragScale = 0.2f;

    // Enough slack that a click with a shaky hand still counts as a click.
    const float DragThreshold = 2.0f;

    const long DoubleClickMilliseconds = 400;

    // Private members

    readonly Range _range;
    readonly VisualElement _box;
    readonly VisualElement _fill;
    readonly Label _readout;
    readonly TextField _input;

    float _value;

    bool _dragging;
    bool _dragged; // Whether this drag has moved far enough to count as one
    bool _dragFine;
    Vector2 _dragOrigin; // Pointer position the drag is measured from
    float _dragPosition; // Bar position it counts from

    bool _editing;
    long _clickTime; // Timestamp of the last click that did not scrub
}

} // namespace SapTest
