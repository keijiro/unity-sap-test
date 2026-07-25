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
    public SequencerUI(VisualElement root, SequencerApp app)
    {
        _app = app;

        root.style.backgroundColor = Background;
        root.style.flexGrow = 1;

        // A scroll view so the grid survives a Game view smaller than the
        // content. Without it the rows get squeezed to zero height and overlap.
        var scroll = new ScrollView();
        scroll.style.flexGrow = 1;
        root.Add(scroll);

        var content = new VisualElement();
        SetPadding(content, 12);
        scroll.Add(content);

        content.Add(BuildTransport());
        content.Add(BuildTimbre());
        content.Add(BuildGrid());
        content.Add(BuildStatus());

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

        // Repaint any cell whose model state no longer matches what is on screen,
        // so edits made outside this UI show up too.
        for (var step = 0; step < StepSequencer.StepCount; step++)
            for (var row = 0; row < StepSequencer.RowCount; row++)
                if (_painted[step, row] != _app.Sequencer.GetCell(step, row))
                    PaintCell(step, row);

        var status = _app.Status;
        _statusLabel.text =
          $"voices {status.activeVoices}/{_app.MaxVoices}   " +
          $"queued {status.queuedNotes}   stolen {status.stolenNotes}   " +
          $"cancelled {status.cancelledNotes}   dropped {status.droppedNotes}   " +
          $"clock lead {_app.Synth.CurrentSample - (long)status.dspSample} samples";
    }

    // Construction

    VisualElement BuildTransport()
    {
        var row = Row();
        row.style.alignItems = Align.Center;
        row.style.marginBottom = 10;

        _playButton = new Button(_app.TogglePlay) { text = "Play" };
        _playButton.style.width = 70;
        _playButton.style.height = 26;
        row.Add(_playButton);

        var clear = new Button(_app.Sequencer.Clear) { text = "Clear" };
        clear.style.width = 70;
        clear.style.height = 26;
        clear.clicked += RefreshAllCells;
        row.Add(clear);

        row.Add(SliderRow("BPM", 40.0f, 240.0f, _app.Sequencer.Bpm, "F0",
                          v => _app.Sequencer.Bpm = v));

        return row;
    }

    // Timbre controls. The synth stores none of this: the values are baked into
    // every note event as it is scheduled.
    VisualElement BuildTimbre()
    {
        var row = Row();
        row.style.flexWrap = Wrap.Wrap;
        row.style.marginBottom = 10;

        row.Add(SliderRow("Mod ratio", 0.5f, 8.0f, _app.Patch.modulatorRatio, "F2",
                          v => _app.Patch.modulatorRatio = v));
        row.Add(SliderRow("Mod index", 0.0f, 12.0f, _app.Patch.modulationIndex, "F2",
                          v => _app.Patch.modulationIndex = v));
        row.Add(SliderRow("Feedback", 0.0f, 8.0f, _app.Patch.feedback, "F2",
                          v => _app.Patch.feedback = v));
        row.Add(SliderRow("Mod decay", 0.01f, 1.0f, _app.Patch.modulator.decay, "F2",
                          v => _app.Patch.modulator.decay = v));
        row.Add(SliderRow("Car decay", 0.01f, 1.0f, _app.Patch.carrier.decay, "F2",
                          v => _app.Patch.carrier.decay = v));
        row.Add(SliderRow("Note length", 0.02f, 1.0f, _app.Patch.duration, "F2",
                          v => _app.Patch.duration = v));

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

            // Same box as a cell, so the label lines up with its own row rather
            // than drifting half a cell against it.
            var name = new Label(NoteName(row));
            name.style.width = 34;
            name.style.height = CellHeight;
            name.style.flexShrink = 0;
            name.style.fontSize = 10;
            name.style.color = LabelColor;
            name.style.unityTextAlign = TextAnchor.MiddleRight;
            name.style.marginRight = 6;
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
        container.style.marginTop = 8;

        _statusLabel = new Label();
        _statusLabel.style.fontSize = 11;
        _statusLabel.style.color = LabelColor;
        container.Add(_statusLabel);

        var hint = new Label("click: toggle    shift+click: accent (higher priority)");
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
    static VisualElement SliderRow(string label, float min, float max, float value,
                                   string format, System.Action<float> onChange)
    {
        var container = Row();
        container.style.alignItems = Align.Center;
        container.style.marginRight = 12;
        container.style.marginBottom = 4;

        var caption = new Label(label);
        caption.style.fontSize = 11;
        caption.style.color = LabelColor;
        caption.style.width = 66;
        caption.style.flexShrink = 0;
        container.Add(caption);

        var readout = new Label(value.ToString(format));
        readout.style.fontSize = 11;
        readout.style.color = ValueColor;
        readout.style.width = 32;
        readout.style.flexShrink = 0;
        readout.style.unityTextAlign = TextAnchor.MiddleRight;

        var slider = new Slider(min, max) { value = value };
        slider.style.width = 96;
        slider.style.flexShrink = 0;
        slider.RegisterValueChangedCallback(e =>
        {
            onChange(e.newValue);
            readout.text = e.newValue.ToString(format);
        });

        container.Add(slider);
        container.Add(readout);

        return container;
    }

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

    // Colors

    static readonly Color Background = new Color(0.11f, 0.11f, 0.13f);
    static readonly Color CellOff = new Color(0.22f, 0.22f, 0.26f);
    static readonly Color CellOffDark = new Color(0.16f, 0.16f, 0.19f);
    static readonly Color CellOn = new Color(0.29f, 0.74f, 0.45f);
    static readonly Color CellAccent = new Color(0.95f, 0.58f, 0.20f);
    static readonly Color BorderColor = new Color(0.0f, 0.0f, 0.0f, 0.0f);
    static readonly Color PlayheadBorder = new Color(1.0f, 1.0f, 1.0f, 0.85f);
    static readonly Color LabelColor = new Color(0.78f, 0.78f, 0.82f);
    static readonly Color ValueColor = new Color(0.55f, 0.85f, 0.95f);
    static readonly Color HintColor = new Color(0.5f, 0.5f, 0.55f);

    // Private members

    readonly SequencerApp _app;
    readonly VisualElement[,] _cells =
      new VisualElement[StepSequencer.StepCount, StepSequencer.RowCount];

    // What each cell currently shows, so Refresh can spot model changes.
    readonly Cell[,] _painted =
      new Cell[StepSequencer.StepCount, StepSequencer.RowCount];

    Button _playButton;
    Label _statusLabel;
    int _highlightedStep = -1;
}

} // namespace SapTest
