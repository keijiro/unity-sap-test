using UnityEngine;
using UnityEngine.UIElements;

using Style = SapTest.UIStyle;

namespace SapTest {

// Builds the test sequencer UI in code.
//
// There is no UXML: the step list is generated anyway, and the surrounding
// chrome is small enough that keeping it here avoids a second place to look.
//
// Every number is edited through a ValueBar and every switch through a
// ValueToggle, so each parameter shows where it sits inside its useful range as
// well as what it currently is. What that range is for each of them is decided
// here; the controls themselves only know how to draw and work one.
//
// Colours and metrics come from UIStyle. Nothing in this file should be naming a
// colour of its own: the point of that file is that the transport, the patch and
// the step list all end up looking like one instrument.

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
        Root.style.backgroundColor = Style.Background;
        Root.style.flexGrow = 1;
        parent.Add(Root);

        // A scroll view so the step list survives a Game view smaller than the
        // content. Without it the rows get squeezed to zero height and overlap.
        var scroll = new ScrollView();
        scroll.style.flexGrow = 1;
        StyleScroller(scroll.verticalScroller);
        StyleScroller(scroll.horizontalScroller);
        Root.Add(scroll);

        var content = new VisualElement();
        Style.SetPadding(content, 12);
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
        // The button carries the transport state as well as the action: lit while
        // it is running, the way a transport usually reads. Only on the change,
        // because assigning an inline style dirties the element whether or not the
        // value is the one it already had.
        var playing = _app.Sequencer.IsPlaying;
        if (playing != _playing)
        {
            _playing = playing;
            _playButton.text = playing ? "Stop" : "Play";
            UpdatePlayButton();
        }

        var step = _app.Sequencer.PlayingStep;
        if (step != _highlightedStep)
        {
            if (_highlightedStep >= 0) HighlightStep(_highlightedStep, false);
            if (step >= 0) HighlightStep(step, true);
            _highlightedStep = step;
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
        var panel = Panel();

        var row = Style.Row();
        row.style.alignItems = Align.Center;
        panel.Add(row);

        _playButton = TextButton("Play", _app.TogglePlay);
        _playButton.style.marginRight = Style.Gap;

        // Registered after the ones TextButton put on, so these have the last word
        // on the border: the pointer must not rub out the lit state, and leaving
        // the button must not rub out the pointer's.
        _playButton.RegisterCallback<PointerEnterEvent>(_ => SetPlayHover(true));
        _playButton.RegisterCallback<PointerLeaveEvent>(_ => SetPlayHover(false));

        row.Add(_playButton);

        var clear = TextButton("Clear", _app.Sequencer.Clear);
        clear.style.marginRight = 16;
        row.Add(clear);

        // A tempo below a walking pace or above a drum machine's top speed is of
        // no interest to the synth, so the bar covers the useful span and typing
        // covers everything else.
        row.Add(Bar("BPM", new ValueBar.Range(40.0f, 300.0f, digits: 1),
                    () => _app.Sequencer.Bpm, v => _app.Sequencer.Bpm = v));

        return panel;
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
        var panel = Panel();

        // Everything that colours the tone. The modulation depth decays away on
        // its own, so this row is entirely the modulator's business. Both depths
        // are in radians, and a handful of them is already well past the point
        // where the spectrum stops being recognizable as two operators.
        panel.Add(Group("Modulator",
          Bar("Ratio", ValueBar.Amount(16.0f), () => _app.Patch.modulatorRatio,
              v => _app.Patch.modulatorRatio = v),
          Bar("Index", ValueBar.Amount(20.0f), () => _app.Patch.modulationIndex,
              v => _app.Patch.modulationIndex = v),
          Bar("Feedback", ValueBar.Amount(8.0f), () => _app.Patch.feedback,
              v => _app.Patch.feedback = v),
          Bar("Decay", ValueBar.Seconds(2.0f), () => _app.Patch.modulatorDecay,
              v => _app.Patch.modulatorDecay = v)));

        // The pitch envelope, which is what a kick is made of: a couple of
        // octaves of sweep over a few tens of milliseconds. Sweep is signed, so a
        // negative value bends up into the note instead of down onto it, and its
        // bar accordingly grows out of the middle rather than up from zero.
        panel.Add(Group("Pitch",
          Bar("Sweep", ValueBar.Signed(4.0f), () => _app.Patch.pitchSweep,
              v => _app.Patch.pitchSweep = v),
          Bar("Decay", ValueBar.Seconds(0.5f), () => _app.Patch.pitchDecay,
              v => _app.Patch.pitchDecay = v)));

        // The carrier's AR envelope plus the output level. Release also decides
        // how long a note holds on to its voice, so it feeds straight into the
        // stealing behaviour, which is why its bar reaches further than anything
        // musical needs.
        panel.Add(Group("Note",
          Bar("Attack", ValueBar.Seconds(1.0f), () => _app.Patch.carrierAttack,
              v => _app.Patch.carrierAttack = v),
          Bar("Release", ValueBar.Seconds(4.0f), () => _app.Patch.carrierRelease,
              v => _app.Patch.carrierRelease = v),
          Bar("Level", ValueBar.Amount(1.0f), () => _app.Patch.level,
              v => _app.Patch.level = v)));

        // The last row carries the panel's bottom padding, so its own trailing
        // gap would double it.
        panel[panel.childCount - 1].style.marginBottom = 0;

        return panel;
    }

    // A titled row of captioned bars.
    static VisualElement Group(string title, params VisualElement[] fields)
    {
        var row = Style.Row();
        row.style.marginBottom = 4;
        row.Add(Title(title, LabelColumn));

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

        // Spacing is the group's business rather than each field's: a wrapped
        // line needs the gap below it as much as the one beside it. The last
        // field goes without, so the panel's padding is the only thing between it
        // and the edge.
        for (var i = 0; i < fields.Length; i++)
        {
            if (i < fields.Length - 1) fields[i].style.marginRight = Style.Gap;
            fields[i].style.marginBottom = 4;
            wrapped.Add(fields[i]);
        }

        row.Add(wrapped);

        return row;
    }

    // The step list: one row per step, holding whether it sounds, its MIDI note
    // number and its length. One note per step, so there is nothing to enter as a
    // chord.
    //
    // Laid out as two banks of eight. One column of sixteen would put a third of
    // the pattern below the fold while leaving more than half the width unused.
    VisualElement BuildSteps()
    {
        var panel = Panel();

        var row = Style.Row();
        panel.Add(row);

        const int half = StepSequencer.StepCount / 2;

        var left = BuildStepColumn(0, half);
        left.style.marginRight = 24;
        row.Add(left);

        // The second bank runs up against the panel's padding, so it needs no gap
        // of its own; one there would sit the whole list left of centre.
        row.Add(BuildStepColumn(half, StepSequencer.StepCount));

        return panel;
    }

    VisualElement BuildStepColumn(int from, int to)
    {
        var column = new VisualElement();
        column.style.flexShrink = 0;

        column.Add(BuildStepHeader());

        for (var step = from; step < to; step++) column.Add(BuildStepRow(step));

        // As in the patch panel, the panel's own padding closes the column off.
        column[column.childCount - 1].style.marginBottom = 0;

        return column;
    }

    VisualElement BuildStepHeader()
    {
        var row = Style.Row();
        row.style.alignItems = Align.Center;
        row.style.marginBottom = 4;

        // The same inset the rows carry for their highlight, or every header sits
        // a few pixels left of the column it names.
        row.style.paddingLeft = StepRowPadding;
        row.style.paddingRight = StepRowPadding;

        // Widths have to match each column's full footprint, trailing gap
        // included, or the headers drift left of what they label.
        row.Add(Title("#", StepNumberWidth + ToggleWidth + Style.Gap));
        row.Add(Title("Note", ValueBar.BoxWidth + Style.Gap));
        row.Add(Title("Length", ValueBar.BoxWidth));

        return row;
    }

    VisualElement BuildStepRow(int step)
    {
        var row = Style.Row();
        row.style.alignItems = Align.Center;
        row.style.height = Style.RowHeight;
        row.style.marginBottom = 2;

        // The row is the playhead's, so its highlight has to reach past the
        // controls on it rather than stopping at the last one.
        Style.SetRadius(row, Style.CornerRadius);
        row.style.paddingLeft = StepRowPadding;
        row.style.paddingRight = StepRowPadding;

        var number = Style.Bare(new Label($"{step + 1:00}"));
        number.style.width = StepNumberWidth;
        number.style.fontSize = Style.FontSize;
        number.style.color = Style.Hint;
        number.style.flexShrink = 0;
        row.Add(number);

        // Whether the step sounds at all, which is how rests are entered.
        var active = new ValueToggle(ToggleWidth);
        active.style.marginRight = Style.Gap;
        active.SetValueWithoutNotify(_app.Sequencer.GetStep(step).active);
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

        // The note, previewed as it changes so that scrubbing the pitch is
        // audible rather than something to press Play to hear.
        var note = Bar(null, NoteRange,
                       () => _app.Sequencer.GetStep(step).noteNumber,
                       v =>
                       {
                           var s = _app.Sequencer.GetStep(step);
                           s.noteNumber = Mathf.RoundToInt(v);
                           _app.Sequencer.SetStep(step, s);
                           _app.PlayPreview(step);
                       });
        note.style.marginRight = Style.Gap;
        row.Add(note);

        row.Add(Bar(null, LengthRange,
                    () => _app.Sequencer.GetStep(step).length,
                    v =>
                    {
                        var s = _app.Sequencer.GetStep(step);
                        s.length = v;
                        _app.Sequencer.SetStep(step, s);
                    }));

        _stepRows[step] = row;
        return row;
    }

    // The diagnostics and, under them, what the controls do. Stacked rather than
    // laid out on one line: together they are wider than a small Game view, and
    // wrapped in a row they turn into a paragraph with the second half indented by
    // whatever gap separated them.
    VisualElement BuildStatus()
    {
        var container = new VisualElement();
        container.style.flexShrink = 0;
        container.style.marginBottom = 10;
        container.style.paddingLeft = 2;

        _statusLabel = Style.Bare(new Label());
        _statusLabel.style.fontSize = Style.FontSize;
        _statusLabel.style.color = Style.Label;
        container.Add(_statusLabel);

        container.Add(Hint("one note per step | note is a MIDI number, " +
                           "length is in steps, pitch sweep is in octaves"));
        container.Add(Hint("drag a bar right or up to raise it, hold shift for " +
                           "fine, double-click to type a value"));

        return container;
    }

    static Label Hint(string text)
    {
        var hint = Style.Bare(new Label(text));
        hint.style.fontSize = Style.FontSize;
        hint.style.color = Style.Hint;
        hint.style.marginTop = 3;

        // So a Game view narrower than the line breaks it instead of cutting a
        // word in half at the edge.
        hint.style.whiteSpace = WhiteSpace.Normal;

        return hint;
    }

    // Interaction

    // Clear rather than the panel's own colour, so the panel shows through and
    // there is only one place the background is decided.
    void HighlightStep(int step, bool on)
      => _stepRows[step].style.backgroundColor = on ? Style.Playing : Color.clear;

    void SetPlayHover(bool on)
    {
        _playHover = on;
        UpdatePlayButton();
    }

    // Lit while the transport runs. The border goes up with the fill, which would
    // otherwise swallow a hairline that dark and leave this the one control on
    // screen without an outline.
    void UpdatePlayButton()
    {
        _playButton.style.backgroundColor = _playing ? Style.Accent : Style.Control;

        Style.SetBorderColor(_playButton,
          _playHover ? Style.ControlHover :
          _playing ? Style.AccentBright : Style.ControlBorder);
    }

    // Element helpers

    // A block of controls on its own slightly lighter background, so the UI reads
    // as a few groups of related things rather than one field of rows.
    static VisualElement Panel()
    {
        var panel = new VisualElement();
        panel.style.backgroundColor = Style.Panel;
        panel.style.flexShrink = 0;
        panel.style.alignSelf = Align.FlexStart; // Only as wide as its contents
        panel.style.marginBottom = 10;
        Style.SetPadding(panel, Style.PanelPadding);
        Style.SetRadius(panel, Style.PanelRadius);
        return panel;
    }

    // A group title or a column header: the same small bold caption either way.
    static Label Title(string text, float width)
    {
        var label = Style.Bare(new Label(text));
        label.style.width = width;
        label.style.height = Style.ControlHeight;
        label.style.fontSize = Style.FontSize;
        label.style.color = Style.Title;
        label.style.unityFontStyleAndWeight = FontStyle.Bold;
        label.style.unityTextAlign = TextAnchor.MiddleLeft;
        label.style.flexShrink = 0;
        return label;
    }

    // A transport button, dressed as the same box as everything else on the row.
    static Button TextButton(string text, System.Action action)
    {
        var button = Style.Bare(new Button(action) { text = text });
        button.style.width = 58;
        button.style.height = Style.ControlHeight;
        button.style.flexShrink = 0;
        button.style.fontSize = Style.FontSize;
        button.style.color = Style.Value;
        Style.SetPadding(button, 0.0f);
        Style.Box(button, Style.Control);

        // The theme's own hover and active colours would show through as a
        // different grey, so the box takes those over as well.
        button.RegisterCallback<PointerEnterEvent>(
          _ => Style.SetBorderColor(button, Style.ControlHover));
        button.RegisterCallback<PointerLeaveEvent>(
          _ => Style.SetBorderColor(button, Style.ControlBorder));

        return button;
    }

    // One parameter, as a bar that shows where it sits, scrubs on a drag and
    // takes a typed value on a double click. Pass a null caption where a column
    // header already names the value.
    //
    // The parameter is passed as a getter/setter pair rather than a value, so the
    // control can also follow the model when it is changed from elsewhere.
    ValueBar Bar(string caption, in ValueBar.Range range,
                 System.Func<float> get, System.Action<float> set)
    {
        var bar = new ValueBar(caption, range);
        bar.SetValueWithoutNotify(get());
        bar.RegisterValueChangedCallback(e => set(e.newValue));

        _syncs.Add(() =>
        {
            var current = get();
            if (bar.value != current) bar.SetValueWithoutNotify(current);
        });

        return bar;
    }

    // The scrollbars, which are the last thing the default theme still draws in
    // this UI: a light track with a raised dragger and a button at each end.
    // Reduced to a dark groove and a plain thumb.
    static void StyleScroller(Scroller scroller)
    {
        var vertical = scroller.direction == SliderDirection.Vertical;

        scroller.style.backgroundColor = Color.clear;
        Style.SetBorderWidth(scroller, 0.0f);

        // The theme sizes a scrollbar for a mouse in a full editor window, which
        // beside 20 unit controls is a slab.
        if (vertical)
            scroller.style.width = ScrollbarThickness;
        else
            scroller.style.height = ScrollbarThickness;

        // Nobody scrolls a list this short one line at a time.
        scroller.lowButton.style.display = DisplayStyle.None;
        scroller.highButton.style.display = DisplayStyle.None;

        var slider = scroller.slider;
        Style.SetMargin(slider, 0.0f);

        var tracker = slider.Q("unity-tracker");
        if (tracker != null)
        {
            tracker.style.backgroundColor = Style.Control;
            Style.SetBorderWidth(tracker, 0.0f);
            Style.SetRadius(tracker, Style.CornerRadius);
        }

        var dragger = slider.Q("unity-dragger");
        if (dragger == null) return;

        dragger.style.backgroundColor = Style.Scrollbar;
        Style.SetBorderWidth(dragger, 0.0f);
        Style.SetRadius(dragger, Style.CornerRadius);
        Style.SetMargin(dragger, 2.0f);

        // The theme gives the thumb a width of its own, which a narrower scroller
        // does not talk it out of.
        if (vertical)
            dragger.style.width = ScrollbarThickness - 4.0f;
        else
            dragger.style.height = ScrollbarThickness - 4.0f;
    }

    // Step parameter ranges

    // A MIDI note number, read out as the note it spells so that the pitch is
    // legible without having to count semitones. Dragging is limited to a
    // musically useful span, which is what makes a semitone a few pixels of
    // travel rather than one; a number from outside it can still be typed.
    static readonly ValueBar.Range NoteRange =
      ValueBar.Integer(24.0f, 108.0f,
                       v => $"{Mathf.RoundToInt(v)} {StepSequencer.NoteName(Mathf.RoundToInt(v))}");

    // A note length in steps. Dragging lands on sixteenths of a bar, since that
    // is where a length either fits the grid or deliberately overlaps the next
    // step; anything in between is a typed value.
    static readonly ValueBar.Range LengthRange = ValueBar.Amount(8.0f, snap: 0.25f);

    // Metrics

    // Shared width of the leading title column, so the group titles line up with
    // the transport buttons above them.
    const float LabelColumn = 76.0f;

    const float StepNumberWidth = 20.0f;

    // Square, which is what a step on and off wants to be.
    const float ToggleWidth = 20.0f;

    // How far a step row is inset, so its highlight has an edge either side of the
    // controls rather than running straight into them.
    const float StepRowPadding = 4.0f;

    const float ScrollbarThickness = 10.0f;

    // Private members

    readonly SequencerApp _app;
    readonly VisualElement[] _stepRows = new VisualElement[StepSequencer.StepCount];

    // One per control, pulling it back in line with the model.
    readonly System.Collections.Generic.List<System.Action> _syncs = new();

    Button _playButton;
    Label _statusLabel;
    bool _playing;
    bool _playHover;
    int _highlightedStep = -1;
}

} // namespace SapTest
