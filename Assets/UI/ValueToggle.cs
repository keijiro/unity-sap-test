using UnityEngine;
using UnityEngine.UIElements;

namespace SapTest {

// The on/off twin of ValueBar: the same box, filled with the accent when it is on
// and empty when it is not.
//
// Written rather than styled out of a Toggle for the same reason ValueBar is not
// a field. A Toggle draws a checkmark from a background image sized for the
// theme's own metrics, which is the one control in this UI that cannot be talked
// down to the size and colour of everything around it.

sealed class ValueToggle : VisualElement, INotifyValueChanged<bool>
{
    public ValueToggle(float width)
    {
        style.width = width;
        style.height = UIStyle.ControlHeight;
        style.flexShrink = 0;
        UIStyle.Box(this, UIStyle.Control);

        RegisterCallback<PointerDownEvent>(e =>
        {
            if (e.button != 0) return;

            value = !_value;
            e.StopPropagation();
        });

        RegisterCallback<PointerEnterEvent>(_ => SetHover(true));
        RegisterCallback<PointerLeaveEvent>(_ => SetHover(false));
    }

    public bool value
    {
        get => _value;
        set
        {
            var previous = _value;
            if (previous == value) return;

            SetValueWithoutNotify(value);

            using var change = ChangeEvent<bool>.GetPooled(previous, _value);
            change.target = this;
            SendEvent(change);
        }
    }

    public void SetValueWithoutNotify(bool newValue)
    {
        _value = newValue;
        style.backgroundColor = _value ? UIStyle.Accent : UIStyle.Control;
    }

    void SetHover(bool on)
      => UIStyle.SetBorderColor(this, on ? UIStyle.ControlHover : UIStyle.ControlBorder);

    bool _value;
}

} // namespace SapTest
