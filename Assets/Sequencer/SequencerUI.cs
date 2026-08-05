using UnityEngine;
using UnityEngine.UIElements;

namespace SapTest {

// Builds the test sequencer UI in code.
//
// There is no UXML: the step list is generated anyway, and the surrounding
// chrome is small enough that keeping it here avoids a second place to look.

sealed class SequencerUI
{
    // The single element this UI owns inside the panel's root. Keeping it
    // separate means a UI reload can drop just this subtree without disturbing
    // anything else the panel put in the root.
    public VisualElement Root { get; }

    public SequencerUI(VisualElement parent, SequencerApp app)
    {
        _app = app;

        Root = new VisualElement();
        Root.style.backgroundColor = Background;
        Root.style.flexGrow = 1;
        parent.Add(Root);

        // A scroll view so the step list survives a Game view smaller than the
        // content. Without it the rows get squeezed to zero height and overlap.
        var scroll = new ScrollView();
        scroll.style.flexGrow = 1;
        Root.Add(scroll);

        var content = new VisualElement();
        SetPadding(content, 12);
        scroll.Add(content);

        content.Add(BuildTransport());
        content.Add(BuildTimbre());

        // Above the steps, because the list is taller than the panel and the
        // diagnostics are what you watch while it plays.
        content.Add(BuildStatus());
        content.Add(BuildSteps());
    }

    // Called every frame to reflect the playhead and the synth diagnostics.
    public void Refresh()
    {
        _playButton.text = _app.Sequencer.IsPlaying ? "Stop" : "Play";

        var playing = _app.Sequencer.PlayingStep;
        if (playing != _highlightedStep)
        {
            if (_highlightedStep >= 0) HighlightStep(_highlightedStep, false);
            if (playing >= 0) HighlightStep(playing, true);
            _highlightedStep = playing;
        }

        // Pull the controls back in line with the model, so edits made outside
        // this UI show up instead of the controls going stale and then writing
        // their old values back on the next drag.
        foreach (var sync in _syncs) sync();

        // Separated by pipes rather than runs of spaces, which collapse to a
        // single space when laid out.
        var status = _app.Status;
        _statusLabel.text =
          $"voices {status.activeVoices}/{_app.MaxVoices} | " +
          $"queued {status.queuedNotes} | stolen {status.stolenNotes} | " +
          $"cancelled {status.cancelledNotes} | dropped {status.droppedNotes} | " +
          $"clock lead {_app.Synth.CurrentSample - (long)status.dspSample} samples";
    }

    // Construction

    VisualElement BuildTransport()
    {
        var row = Row();
        row.style.alignItems = Align.Center;
        row.style.marginBottom = 10;

        _playButton = Bare(new Button(_app.TogglePlay) { text = "Play" });
        _playButton.style.width = 70;
        _playButton.style.height = 26;
        _playButton.style.marginRight = 8;
        row.Add(_playButton);

        var clear = Bare(new Button(_app.Sequencer.Clear) { text = "Clear" });
        clear.style.width = 70;
        clear.style.height = 26;
        clear.style.marginRight = 16;
        row.Add(clear);

        var bpm = FieldRow("BPM", () => _app.Sequencer.Bpm, v => _app.Sequencer.Bpm = v);

        // No trailing margin here: this row centres its children, and the gap
        // meant for stacked field lines would push the caption off the buttons.
        bpm.style.marginBottom = 0;
        row.Add(bpm);

        return row;
    }

    // The patch, minus the three values the step list decides: pitch, start
    // position and note length. Priority is left at the template's value, so the
    // pool only ever has to steal between equals; cancellation is exercised by
    // the offline tests rather than from here.
    //
    // The synth stores none of this. The values are baked into each event as it
    // is scheduled, so edits only affect notes started from then on.
    VisualElement BuildTimbre()
    {
        var panel = new VisualElement();
        panel.style.flexShrink = 0;
        panel.style.marginBottom = 8;

        // Everything that colours the tone. The modulation depth decays away on
        // its own, so this row is entirely the modulator's business.
        panel.Add(Group("Modulator",
          FieldRow("Ratio", () => _app.Patch.modulatorRatio,
                   v => _app.Patch.modulatorRatio = v),
          FieldRow("Index", () => _app.Patch.modulationIndex,
                   v => _app.Patch.modulationIndex = v),
          FieldRow("Feedback", () => _app.Patch.feedback,
                   v => _app.Patch.feedback = v),
          FieldRow("Decay", () => _app.Patch.modulatorDecay,
                   v => _app.Patch.modulatorDecay = v)));

        // The pitch envelope, which is what a kick is made of: a couple of
        // octaves of sweep over a few tens of milliseconds. Sweep is signed, so a
        // negative value bends up into the note instead of down onto it.
        panel.Add(Group("Pitch",
          FieldRow("Sweep", () => _app.Patch.pitchSweep,
                   v => _app.Patch.pitchSweep = v),
          FieldRow("Decay", () => _app.Patch.pitchDecay,
                   v => _app.Patch.pitchDecay = v)));

        // The carrier's AR envelope plus the output level. Release also decides
        // how long a note holds on to its voice, so it feeds straight into the
        // stealing behaviour.
        panel.Add(Group("Note",
          FieldRow("Attack", () => _app.Patch.carrierAttack,
                   v => _app.Patch.carrierAttack = v),
          FieldRow("Release", () => _app.Patch.carrierRelease,
                   v => _app.Patch.carrierRelease = v),
          FieldRow("Level", () => _app.Patch.level,
                   v => _app.Patch.level = v)));

        return panel;
    }

    // A titled row of captioned fields.
    static VisualElement Group(string title, params VisualElement[] fields)
    {
        var row = Row();

        var caption = Bare(new Label(title));
        caption.style.fontSize = 11;
        caption.style.color = GroupColor;
        caption.style.unityFontStyleAndWeight = FontStyle.Bold;
        caption.style.width = LabelColumn;
        caption.style.height = FieldHeight; // Same box as a field line
        caption.style.flexShrink = 0;
        caption.style.unityTextAlign = TextAnchor.MiddleLeft;
        row.Add(caption);

        // The fields wrap inside their own container rather than in the row, so a
        // line that does not fit starts at the label column instead of dropping
        // back to the far left margin.
        // It takes the rest of the row rather than sizing to its content: left to
        // resolve its own width, a wrapping container can settle on exactly the
        // width its items need and then still wrap one of them onto a second line.
        var wrapped = new VisualElement();
        wrapped.style.flexDirection = FlexDirection.Row;
        wrapped.style.flexWrap = Wrap.Wrap;
        wrapped.style.flexGrow = 1;
        wrapped.style.flexShrink = 1;
        foreach (var field in fields) wrapped.Add(field);
        row.Add(wrapped);

        return row;
    }

    // The step list: one row per step, holding whether it sounds, its MIDI note
    // number and its length. One note per step, so there is nothing to enter as a
    // chord. Both values are typed in rather than dragged, so nothing caps them
    // at a musically sensible range.
    //
    // Laid out as two banks of eight. One column of sixteen would put a third of
    // the pattern below the fold while leaving more than half the width unused.
    VisualElement BuildSteps()
    {
        var row = Row();
        const int half = StepSequencer.StepCount / 2;

        row.Add(BuildStepColumn(0, half));
        row.Add(BuildStepColumn(half, StepSequencer.StepCount));

        return row;
    }

    VisualElement BuildStepColumn(int from, int to)
    {
        var column = new VisualElement();
        column.style.flexShrink = 0;
        column.style.marginRight = 24;

        column.Add(BuildStepHeader());

        for (var step = from; step < to; step++) column.Add(BuildStepRow(step));

        return column;
    }

    VisualElement BuildStepHeader()
    {
        var row = Row();
        row.style.alignItems = Align.Center;
        row.style.marginBottom = 4;

        // Widths have to match each column's full footprint, trailing gap
        // included, or the headers drift left of what they label.
        row.Add(HeaderLabel("#", StepNumberWidth + ToggleWidth + FieldGap));
        row.Add(HeaderLabel("Note", FieldWidth + FieldGap + NoteNameWidth + FieldGap));
        row.Add(HeaderLabel("Length", FieldWidth));

        return row;
    }

    static Label HeaderLabel(string text, float width)
    {
        var label = Bare(new Label(text));
        label.style.width = width;
        label.style.fontSize = 11;
        label.style.color = GroupColor;
        label.style.unityFontStyleAndWeight = FontStyle.Bold;
        label.style.flexShrink = 0;
        return label;
    }

    VisualElement BuildStepRow(int step)
    {
        var row = Row();
        row.style.alignItems = Align.Center;
        row.style.height = FieldHeight;
        row.style.marginBottom = 2;

        var number = Bare(new Label($"{step + 1:00}"));
        number.style.width = StepNumberWidth;
        number.style.fontSize = 10;
        number.style.color = LabelColor;
        number.style.flexShrink = 0;
        row.Add(number);

        // Whether the step sounds at all, which is how rests are entered.
        var active = Bare(new Toggle { value = _app.Sequencer.GetStep(step).active });
        active.style.width = ToggleWidth;
        active.style.height = FieldHeight;
        active.style.marginRight = FieldGap;
        active.style.flexShrink = 0;
        active.RegisterValueChangedCallback(e =>
        {
            var s = _app.Sequencer.GetStep(step);
            s.active = e.newValue;
            _app.Sequencer.SetStep(step, s);

            // Audition it, so enabling a step gives immediate feedback.
            if (e.newValue) _app.PlayPreview(step);
        });
        _syncs.Add(() =>
        {
            var current = _app.Sequencer.GetStep(step).active;
            if (active.value != current) active.SetValueWithoutNotify(current);
        });
        row.Add(active);

        // The MIDI note number, with the note it spells out shown beside it.
        row.Add(NoteNumberField(step));

        row.Add(NumberField(() => _app.Sequencer.GetStep(step).length,
                            v => { var s = _app.Sequencer.GetStep(step); s.length = v;
                                   _app.Sequencer.SetStep(step, s); }));

        _stepRows[step] = row;
        return row;
    }

    VisualElement NoteNumberField(int step)
    {
        var container = Row();
        container.style.alignItems = Align.Center;
        container.style.marginRight = FieldGap;

        var name = Bare(new Label());
        name.style.width = NoteNameWidth;
        name.style.fontSize = 11;
        name.style.color = ValueColor;
        name.style.flexShrink = 0;
        name.style.marginLeft = FieldGap;

        var field = NumericField(new IntegerField
          { value = _app.Sequencer.GetStep(step).noteNumber });

        field.RegisterValueChangedCallback(e =>
        {
            var s = _app.Sequencer.GetStep(step);
            s.noteNumber = e.newValue;
            _app.Sequencer.SetStep(step, s);

            name.text = StepSequencer.NoteName(e.newValue);
            _app.PlayPreview(step);
        });

        _syncs.Add(() =>
        {
            var current = _app.Sequencer.GetStep(step).noteNumber;
            if (field.value == current) return;

            field.SetValueWithoutNotify(current);
            name.text = StepSequencer.NoteName(current);
        });

        name.text = StepSequencer.NoteName(field.value);

        container.Add(field);
        container.Add(name);

        return container;
    }

    // Interaction

    void HighlightStep(int step, bool on)
      => _stepRows[step].style.backgroundColor = on ? StepHighlight : Background;

    // Element helpers

    // Rows must not shrink: in a column that is taller than its container, the
    // default flex-shrink collapses them and the content overlaps.
    static VisualElement Row()
    {
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.FlexStart;
        row.style.flexShrink = 0;
        return row;
    }

    // Shared sizing for every numeric field.
    //
    // The theme dresses a field for a 14px font with 10px of padding inside its
    // input element, which a row this short crushes to a couple of pixels of text.
    // Both come down to match the labels around them.
    static T NumericField<T>(T field) where T : VisualElement
    {
        Bare(field);
        field.style.height = FieldHeight;
        field.style.flexShrink = 0;
        field.style.fontSize = FieldFontSize;

        // Two children at most: the field's own label, present only when it was
        // given one, and the input element the text lives in.
        foreach (var child in field.Children())
        {
            SetMargin(child, 0.0f);
            child.style.flexShrink = 0;
            child.style.fontSize = FieldFontSize;

            if (child is Label caption)
            {
                SetPadding(caption, 0.0f);
                caption.style.width = CaptionWidth;
                caption.style.minWidth = CaptionWidth;
                caption.style.color = LabelColor;
                caption.style.unityTextAlign = TextAnchor.MiddleLeft;
            }
            else
            {
                SetPadding(child, 2.0f);
                child.style.paddingLeft = 5.0f;
                child.style.width = FieldWidth;
            }
        }

        return field;
    }

    // A bare float entry field, used for a step's note length. It has no label,
    // so unlike the captioned fields there is nothing to drag on.
    VisualElement NumberField(System.Func<float> get, System.Action<float> set)
    {
        var field = NumericField(new FloatField { value = get() });

        field.RegisterValueChangedCallback(e => set(e.newValue));

        _syncs.Add(() =>
        {
            var current = get();
            if (field.value != current) field.SetValueWithoutNotify(current);
        });

        return field;
    }

    // A captioned float entry field, used for the patch parameters.
    //
    // The caption is the field's own label rather than a separate one next to it.
    // TextValueField attaches a FieldMouseDragger to its label, so giving the
    // field a label of its own is what makes the value scrubbable by dragging
    // across the caption, the way an Inspector field behaves. Note that this only
    // works while isDelayed is off; with it on the drag produces no change at all.
    //
    // The parameter is passed as a getter/setter pair rather than a value, so the
    // control can also follow the model when it is changed from elsewhere.
    VisualElement FieldRow(string label, System.Func<float> get, System.Action<float> set)
    {
        var field = NumericField(new FloatField(label) { value = get() });
        field.style.marginRight = FieldGap;
        field.style.marginBottom = 4;

        field.RegisterValueChangedCallback(e => set(e.newValue));

        _syncs.Add(() =>
        {
            var current = get();
            if (field.value != current) field.SetValueWithoutNotify(current);
        });

        return field;
    }

    VisualElement BuildStatus()
    {
        var container = Row();
        container.style.alignItems = Align.Center;
        container.style.flexWrap = Wrap.Wrap;
        container.style.marginBottom = 8;

        _statusLabel = Bare(new Label());
        _statusLabel.style.fontSize = 11;
        _statusLabel.style.color = LabelColor;
        container.Add(_statusLabel);

        var hint = Bare(new Label("one note per step | note is a MIDI number, length is in steps, pitch sweep is in octaves | drag a caption to scrub it"));
        hint.style.fontSize = 11;
        hint.style.color = HintColor;
        hint.style.marginLeft = 16;
        container.Add(hint);

        return container;
    }

    // The default theme gives Label a top margin and vertical padding, and Button,
    // Toggle and the numeric fields a margin on every side. Everything here is positioned by
    // hand, so those defaults have to go: left over on a Label they push the text
    // out of line with the control it labels, and they inflate every row by the
    // same amount.
    static T Bare<T>(T element) where T : VisualElement
    {
        SetMargin(element, 0.0f);
        if (element is Label) SetPadding(element, 0.0f);
        return element;
    }

    static void SetMargin(VisualElement element, float value)
      => (element.style.marginLeft, element.style.marginRight,
          element.style.marginTop, element.style.marginBottom) =
         (value, value, value, value);

    static void SetPadding(VisualElement element, float value)
      => (element.style.paddingLeft, element.style.paddingRight,
          element.style.paddingTop, element.style.paddingBottom) =
         (value, value, value, value);

    // Metrics

    // Shared width of the leading label column, so the group titles line up with
    // the transport buttons above them.
    const float LabelColumn = 76.0f;

    const float CaptionWidth = 56.0f;
    const float FieldWidth = 64.0f;
    const float FieldGap = 6.0f;

    const float StepNumberWidth = 20.0f;

    // The theme's checkmark is 24 wide, and anything narrower makes it overhang.
    const float ToggleWidth = 24.0f;

    const float NoteNameWidth = 34.0f;

    // Matches the labels, so a value and its caption look like one line of text.
    const float FieldFontSize = 11.0f;

    // Fields, like sliders, need a definite height or their inner input container
    // resolves to zero. This matches the theme's own min-height, which would
    // override anything smaller anyway; every box on a row is pinned to it so the
    // captions line up.
    const float FieldHeight = 24.0f;

    // Colors

    static readonly Color Background = new Color(0.11f, 0.11f, 0.13f);
    static readonly Color StepHighlight = new Color(0.20f, 0.26f, 0.22f);
    static readonly Color LabelColor = new Color(0.78f, 0.78f, 0.82f);
    static readonly Color GroupColor = new Color(0.62f, 0.66f, 0.74f);
    static readonly Color ValueColor = new Color(0.55f, 0.85f, 0.95f);
    static readonly Color HintColor = new Color(0.5f, 0.5f, 0.55f);

    // Private members

    readonly SequencerApp _app;
    readonly VisualElement[] _stepRows = new VisualElement[StepSequencer.StepCount];

    // One per control, pulling it back in line with the model.
    readonly System.Collections.Generic.List<System.Action> _syncs = new();

    Button _playButton;
    Label _statusLabel;
    int _highlightedStep = -1;
}

} // namespace SapTest
