using UnityEngine;
using UnityEngine.UIElements;

using Cell = SapTest.StepSequencer.Cell;

namespace SapTest {

// Builds the test sequencer UI in code.
//
// There is no UXML: the grid is generated anyway, and the surrounding chrome is
// small enough that keeping it here avoids a second place to look.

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

        // A scroll view so the grid survives a Game view smaller than the
        // content. Without it the rows get squeezed to zero height and overlap.
        var scroll = new ScrollView();
        scroll.style.flexGrow = 1;
        Root.Add(scroll);

        var content = new VisualElement();
        SetPadding(content, 12);
        scroll.Add(content);

        content.Add(BuildTransport());
        content.Add(BuildTimbre());

        // Above the grid, because the grid is taller than the panel and the
        // diagnostics are what you watch while it plays.
        content.Add(BuildStatus());
        content.Add(BuildGrid());

        RefreshAllCells();
    }

    // Called every frame to reflect the playhead and the synth diagnostics.
    public void Refresh()
    {
        _playButton.text = _app.Sequencer.IsPlaying ? "Stop" : "Play";

        var playing = _app.Sequencer.PlayingStep;
        if (playing != _highlightedStep)
        {
            if (_highlightedStep >= 0) HighlightColumn(_highlightedStep, false);
            if (playing >= 0) HighlightColumn(playing, true);
            _highlightedStep = playing;
        }

        // Pull the sliders and the grid back in line with the model, so edits
        // made outside this UI show up instead of the controls going stale and
        // then writing their old values back on the next drag.
        foreach (var sync in _syncs) sync();

        // Repaint any cell whose model state no longer matches what is on screen.
        for (var step = 0; step < StepSequencer.StepCount; step++)
            for (var row = 0; row < StepSequencer.RowCount; row++)
                if (_painted[step, row] != _app.Sequencer.GetCell(step, row))
                    PaintCell(step, row);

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
        clear.clicked += RefreshAllCells;
        row.Add(clear);

        var bpm = SliderRow("BPM", 40.0f, 240.0f,
                            () => _app.Sequencer.Bpm, v => _app.Sequencer.Bpm = v, "F0");

        // No trailing margin here: this row centres its children, and the gap
        // meant for stacked slider lines would push the caption off the buttons.
        bpm.style.marginBottom = 0;
        row.Add(bpm);

        return row;
    }

    // Every parameter of the note event except the three the grid itself
    // decides: pitch, step position, and the accent flag that sets priority.
    //
    // The synth stores none of this. The values are baked into each event as it
    // is scheduled, so edits only affect notes started from then on.
    VisualElement BuildTimbre()
    {
        var panel = new VisualElement();
        panel.style.flexShrink = 0;
        panel.style.marginBottom = 8;

        panel.Add(Group("Operators",
          SliderRow("Car ratio", 0.5f, 8.0f,
                    () => _app.Patch.carrierRatio, v => _app.Patch.carrierRatio = v, "F2"),
          SliderRow("Mod ratio", 0.5f, 8.0f,
                    () => _app.Patch.modulatorRatio, v => _app.Patch.modulatorRatio = v, "F2"),
          SliderRow("Mod index", 0.0f, 12.0f,
                    () => _app.Patch.modulationIndex, v => _app.Patch.modulationIndex = v, "F2"),
          SliderRow("Feedback", 0.0f, 8.0f,
                    () => _app.Patch.feedback, v => _app.Patch.feedback = v, "F2")));

        // Shapes the output level.
        panel.Add(Group("Carrier env",
          SliderRow("Attack", 0.0f, 0.5f,
                    () => _app.Patch.carrier.attack, v => _app.Patch.carrier.attack = v, "F3"),
          SliderRow("Decay", 0.0f, 1.0f,
                    () => _app.Patch.carrier.decay, v => _app.Patch.carrier.decay = v, "F3"),
          SliderRow("Sustain", 0.0f, 1.0f,
                    () => _app.Patch.carrier.sustain, v => _app.Patch.carrier.sustain = v, "F2"),
          // Also decides how long a note holds on to its voice, so it feeds
          // straight into the stealing behaviour.
          SliderRow("Release", MinRelease, 2.0f,
                    () => _app.Patch.carrier.release, v => _app.Patch.carrier.release = v, "F3")));

        // Shapes the modulation depth, which is where most of the FM character
        // comes from.
        panel.Add(Group("Mod env",
          SliderRow("Attack", 0.0f, 0.5f,
                    () => _app.Patch.modulator.attack, v => _app.Patch.modulator.attack = v, "F3"),
          SliderRow("Decay", 0.0f, 1.0f,
                    () => _app.Patch.modulator.decay, v => _app.Patch.modulator.decay = v, "F3"),
          SliderRow("Sustain", 0.0f, 1.0f,
                    () => _app.Patch.modulator.sustain, v => _app.Patch.modulator.sustain = v, "F2"),
          SliderRow("Release", MinRelease, 2.0f,
                    () => _app.Patch.modulator.release, v => _app.Patch.modulator.release = v, "F3")));

        panel.Add(Group("Note",
          SliderRow("Velocity", 0.0f, 1.0f,
                    () => _app.Patch.velocity, v => _app.Patch.velocity = v, "F2"),
          SliderRow("Length", 0.02f, 1.0f,
                    () => _app.Patch.duration, v => _app.Patch.duration = v, "F2")));

        return panel;
    }

    // A titled row of sliders.
    static VisualElement Group(string title, params VisualElement[] sliders)
    {
        var row = Row();

        var caption = Bare(new Label(title));
        caption.style.fontSize = 11;
        caption.style.color = GroupColor;
        caption.style.unityFontStyleAndWeight = FontStyle.Bold;
        caption.style.width = LabelColumn;
        caption.style.height = SliderHeight; // Same box as a slider line
        caption.style.flexShrink = 0;
        caption.style.unityTextAlign = TextAnchor.MiddleLeft;
        row.Add(caption);

        // The sliders wrap inside their own container rather than in the row, so
        // a line that does not fit starts at the label column instead of dropping
        // back to the far left margin.
        var wrapped = new VisualElement();
        wrapped.style.flexDirection = FlexDirection.Row;
        wrapped.style.flexWrap = Wrap.Wrap;
        wrapped.style.flexShrink = 1;
        foreach (var slider in sliders) wrapped.Add(slider);
        row.Add(wrapped);

        return row;
    }

    VisualElement BuildGrid()
    {
        var grid = new VisualElement();
        grid.style.flexShrink = 0;

        // Highest pitch on top, the way a piano roll reads.
        for (var row = StepSequencer.RowCount - 1; row >= 0; row--)
        {
            var line = Row();

            // Exactly the same box as a cell, so the label sits level with its
            // own row instead of drifting against it.
            var name = Bare(new Label(NoteName(row)));
            name.style.width = LabelColumn;
            name.style.height = CellHeight;
            name.style.flexShrink = 0;
            name.style.fontSize = 10;
            name.style.color = LabelColor;
            name.style.unityTextAlign = TextAnchor.MiddleRight;
            name.style.paddingRight = 8;
            name.style.marginBottom = CellGap;
            line.Add(name);

            for (var step = 0; step < StepSequencer.StepCount; step++)
            {
                var cell = new VisualElement();
                cell.style.width = 26;
                cell.style.height = CellHeight;
                cell.style.flexShrink = 0;
                cell.style.marginRight = CellGap;
                cell.style.marginBottom = CellGap;
                SetBorderWidth(cell, 1);
                SetBorderRadius(cell, 3);

                // Capture the coordinates for the callback.
                var (s, r) = (step, row);
                cell.RegisterCallback<PointerDownEvent>(e => OnCellDown(s, r, e));

                _cells[step, row] = cell;
                line.Add(cell);
            }

            // A little air between octaves.
            if (row % 12 == 0) line.style.marginBottom = 4;

            grid.Add(line);
        }

        return grid;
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

        var hint = Bare(new Label("click: toggle | shift+click: accent (higher priority)"));
        hint.style.fontSize = 11;
        hint.style.color = HintColor;
        hint.style.marginLeft = 16;
        container.Add(hint);

        return container;
    }

    // Interaction

    void OnCellDown(int step, int row, PointerDownEvent e)
    {
        var current = _app.Sequencer.GetCell(step, row);

        // Shift toggles the accent state, a plain click the normal one.
        var target = e.shiftKey
          ? (current == Cell.Accent ? Cell.Off : Cell.Accent)
          : (current == Cell.Off ? Cell.On : Cell.Off);

        _app.Sequencer.SetCell(step, row, target);
        PaintCell(step, row);

        // Audition the note so editing gives immediate feedback.
        if (target != Cell.Off) _app.PlayPreview(row, target == Cell.Accent);
    }

    // Painting

    void RefreshAllCells()
    {
        for (var step = 0; step < StepSequencer.StepCount; step++)
            for (var row = 0; row < StepSequencer.RowCount; row++)
                PaintCell(step, row);
    }

    void PaintCell(int step, int row)
    {
        var cell = _cells[step, row];
        if (cell == null) return;

        var state = _app.Sequencer.GetCell(step, row);
        _painted[step, row] = state;

        cell.style.backgroundColor = state switch
        {
            Cell.On => CellOn,
            Cell.Accent => CellAccent,
            _ => IsBlackKey(row) ? CellOffDark : CellOff
        };

        SetBorderColor(cell, step == _highlightedStep ? PlayheadBorder : BorderColor);
    }

    void HighlightColumn(int step, bool on)
    {
        for (var row = 0; row < StepSequencer.RowCount; row++)
            SetBorderColor(_cells[step, row], on ? PlayheadBorder : BorderColor);
    }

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

    // A labelled slider that keeps a live readout of its value next to it.
    //
    // The parameter is passed as a getter/setter pair rather than a value, so the
    // control can also follow the model when it is changed from elsewhere.
    VisualElement SliderRow(string label, float min, float max,
                            System.Func<float> get, System.Action<float> set,
                            string format)
    {
        var value = get();

        var container = Row();
        container.style.alignItems = Align.Center;
        container.style.height = SliderHeight;
        container.style.marginRight = SliderGap;
        container.style.marginBottom = 4;

        var caption = Bare(new Label(label));
        caption.style.fontSize = 11;
        caption.style.color = LabelColor;
        caption.style.width = CaptionWidth;
        caption.style.flexShrink = 0;
        container.Add(caption);

        var readout = Bare(new Label(value.ToString(format)));
        readout.style.fontSize = 11;
        readout.style.color = ValueColor;
        readout.style.width = ReadoutWidth;
        readout.style.flexShrink = 0;
        readout.style.unityTextAlign = TextAnchor.MiddleRight;

        var slider = Bare(new Slider(min, max) { value = value });
        slider.style.width = SliderWidth;
        slider.style.height = SliderHeight;
        slider.style.flexShrink = 0;
        slider.RegisterValueChangedCallback(e =>
        {
            set(e.newValue);
            readout.text = e.newValue.ToString(format);
        });

        // Follow the model when it is changed from outside this UI. While the
        // user drags, the setter above keeps the two equal, so this never fights
        // the interaction.
        _syncs.Add(() =>
        {
            var current = get();
            if (slider.value == current) return;

            slider.SetValueWithoutNotify(current);
            readout.text = current.ToString(format);
        });

        container.Add(slider);
        container.Add(readout);

        return container;
    }

    // The default theme gives Label a top margin and vertical padding, and Button
    // and Slider a margin on every side. Everything here is positioned by hand,
    // so those defaults have to go: left over on a Label they push the text out
    // of line with the cells or the slider it labels, and they inflate every grid
    // row by the same amount.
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

    static void SetBorderWidth(VisualElement element, float value)
      => (element.style.borderLeftWidth, element.style.borderRightWidth,
          element.style.borderTopWidth, element.style.borderBottomWidth) =
         (value, value, value, value);

    static void SetBorderRadius(VisualElement element, float value)
      => (element.style.borderTopLeftRadius, element.style.borderTopRightRadius,
          element.style.borderBottomLeftRadius, element.style.borderBottomRightRadius) =
         (value, value, value, value);

    static void SetBorderColor(VisualElement element, Color color)
      => (element.style.borderLeftColor, element.style.borderRightColor,
          element.style.borderTopColor, element.style.borderBottomColor) =
         (color, color, color, color);

    static readonly string[] NoteNames =
      { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };

    static string NoteName(int row)
    {
        var midi = StepSequencer.BaseNoteNumber + row;
        return NoteNames[midi % 12] + (midi / 12 - 1);
    }

    static bool IsBlackKey(int row)
      => NoteNames[(StepSequencer.BaseNoteNumber + row) % 12].Length > 1;

    // Metrics

    const float CellHeight = 16.0f;
    const float CellGap = 2.0f;

    // Shared width of the leading label column, so the grid cells and the
    // timbre sliders line up on the same left edge.
    const float LabelColumn = 76.0f;

    // Sized so four fit beside the label column once the scroll view's vertical
    // scrollbar has taken its share of the width. They still wrap gracefully,
    // onto the label column, if it gets narrower than that.
    const float CaptionWidth = 56.0f;
    const float SliderWidth = 64.0f;
    const float ReadoutWidth = 30.0f;
    const float SliderGap = 6.0f;

    // A Slider needs a definite height, or its inner input container resolves to
    // zero and the track and handle float above the row. This matches the theme's
    // own min-height, which would override anything smaller anyway; every box on
    // a slider line is pinned to it so the captions line up.
    const float SliderHeight = 24.0f;

    // A release of exactly zero would cut the note off at gate end and click, so
    // the sliders stop just short of it.
    const float MinRelease = 0.005f;

    // Colors

    static readonly Color Background = new Color(0.11f, 0.11f, 0.13f);
    static readonly Color CellOff = new Color(0.22f, 0.22f, 0.26f);
    static readonly Color CellOffDark = new Color(0.16f, 0.16f, 0.19f);
    static readonly Color CellOn = new Color(0.29f, 0.74f, 0.45f);
    static readonly Color CellAccent = new Color(0.95f, 0.58f, 0.20f);
    static readonly Color BorderColor = new Color(0.0f, 0.0f, 0.0f, 0.0f);
    static readonly Color PlayheadBorder = new Color(1.0f, 1.0f, 1.0f, 0.85f);
    static readonly Color LabelColor = new Color(0.78f, 0.78f, 0.82f);
    static readonly Color GroupColor = new Color(0.62f, 0.66f, 0.74f);
    static readonly Color ValueColor = new Color(0.55f, 0.85f, 0.95f);
    static readonly Color HintColor = new Color(0.5f, 0.5f, 0.55f);

    // Private members

    readonly SequencerApp _app;
    readonly VisualElement[,] _cells =
      new VisualElement[StepSequencer.StepCount, StepSequencer.RowCount];

    // What each cell currently shows, so Refresh can spot model changes.
    readonly Cell[,] _painted =
      new Cell[StepSequencer.StepCount, StepSequencer.RowCount];

    // One per slider, pulling the control back in line with the model.
    readonly System.Collections.Generic.List<System.Action> _syncs = new();

    Button _playButton;
    Label _statusLabel;
    int _highlightedStep = -1;
}

} // namespace SapTest
