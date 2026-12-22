namespace Matinee.App.Gamepads;

/// <summary>Turns what the controllers report into presses, repeats and releases. All of it on the UI thread; several
/// controllers act as one.</summary>
/// <param name="post">Runs work on the UI thread, for the repeats.</param>
/// <param name="names">Kept at those of the controller used last.</param>
public sealed class GamepadInput(TimeProvider time, Action<Action> post, PadNamesInUse names)
{
    private static readonly TimeSpan RepeatDelay = TimeSpan.FromMilliseconds(400), RepeatInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>A stick or trigger is pressed from here, and let go under the second: held near one value it doesn't
    /// flicker.</summary>
    private const double PressedFrom = 0.55, LetGoUnder = 0.35;

    /// <summary>How much stronger the other direction must be to take over: near the diagonal a hand shakes.</summary>
    private const double Stronger = 0.1;

    /// <summary>One thing that can hold a button down: the D-pad and the stick of one controller are two.</summary>
    private readonly record struct Holder(uint Pad, bool IsAxis, PadButton Button);

    private readonly HashSet<Holder> _held = [];
    private readonly HashSet<Holder> _ignored = []; // down, but doing nothing until pressed again
    private readonly Dictionary<uint, (double X, double Y)> _sticks = [];
    private readonly Dictionary<uint, PadNames> _names = [];
    private uint? _usedLast; // or, until one is used, the first one there
    private (PadButton Button, ITimer Timer)? _repeat;

    /// <summary>A button, and whether it is only still held.</summary>
    public event Action<PadButton, bool>? Pressed;

    /// <summary>Comes once for every press that wasn't a repeat.</summary>
    public event Action<PadButton>? Released;

    /// <summary>Which buttons repeat while held.</summary>
    public Func<PadButton, bool> Repeats { get; set; } = RepeatsOnAPage;

    public static bool RepeatsOnAPage(PadButton button) => button is PadButton.Up or PadButton.Down or PadButton.Left
        or PadButton.Right or PadButton.LT or PadButton.RT or PadButton.VolumeUp or PadButton.VolumeDown;

    /// <summary>Off while Matinee isn't in front, or is told not to use gamepads. What is down when it goes on again belongs to
    /// something else.</summary>
    public bool IsListening
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            if (!value) LetGo();
        }
    }

    public void Attach(IGamepadSource source)
    {
        source.Found += (pad, printed) =>
        {
            _names[pad] = printed;
            if (_usedLast is null) UseNamesOf(pad);
        };
        source.ButtonChanged += (pad, button, isDown) => Set(new Holder(pad, false, button), isDown);
        source.AxisChanged += OnAxis;
        source.Lost += OnLost;
    }

    /// <summary>What is held does nothing until it is pressed again: what it was pressed for is gone.</summary>
    public void LetGo()
    {
        var held = _held.ToList();
        _ignored.UnionWith(held);
        foreach (var holder in held) Remove(holder);
    }

    private void UseNamesOf(uint pad)
    {
        _usedLast = pad;
        if (_names.TryGetValue(pad, out var printed)) names.Current = printed;
    }

    private void OnLost(uint pad)
    {
        _names.Remove(pad);
        if (_usedLast == pad) _usedLast = null; // its names stay until another one is used or found
        _sticks.Remove(pad);
        _ignored.RemoveWhere(h => h.Pad == pad);
        foreach (var holder in _held.Where(h => h.Pad == pad).ToList()) Remove(holder);
    }

    private void OnAxis(uint pad, PadAxis axis, double value)
    {
        switch (axis)
        {
            case PadAxis.LT:
                Move(pad, value, PadButton.LT);
                break;
            case PadAxis.RT:
                Move(pad, value, PadButton.RT);
                break;
            case PadAxis.RightY:
                Move(pad, -value, PadButton.VolumeUp);
                Move(pad, value, PadButton.VolumeDown);
                break;
            default:
                var stick = _sticks.GetValueOrDefault(pad);
                _sticks[pad] = stick = axis == PadAxis.LeftX ? (value, stick.Y) : (stick.X, value);
                MoveStick(pad, stick.X, stick.Y);
                break;
        }
    }

    private void Move(uint pad, double value, PadButton button)
    {
        var holder = new Holder(pad, true, button);
        if (value > PressedFrom && !IsDown(holder)) Set(holder, true);
        else if (value < LetGoUnder) Set(holder, false);
    }

    private void MoveStick(uint pad, double x, double y)
    {
        ReadOnlySpan<(PadButton Button, double Value)> all = [(PadButton.Up, -y), (PadButton.Down, y), (PadButton.Left, -x), (PadButton.Right, x)];
        (PadButton Button, double Value)? now = null;
        var strongest = all[0];
        foreach (var one in all)
        {
            if (IsDown(new Holder(pad, true, one.Button))) now = one;
            if (one.Value > strongest.Value) strongest = one;
        }
        if (now is { } current)
        {
            var isOver = current.Value < LetGoUnder;
            if (!isOver && (strongest.Value <= PressedFrom || strongest.Value <= current.Value + Stronger)) return;
            Set(new Holder(pad, true, current.Button), false);
        }
        if (strongest.Value > PressedFrom) Set(new Holder(pad, true, strongest.Button), true);
    }

    private bool IsDown(Holder holder) => _held.Contains(holder) || _ignored.Contains(holder);

    private void Set(Holder holder, bool isDown)
    {
        if (!isDown)
        {
            if (!_ignored.Remove(holder)) Remove(holder);
            return;
        }
        if (!IsListening)
        {
            _ignored.Add(holder);
            return;
        }
        UseNamesOf(holder.Pad);
        var isHeldAlready = _held.Any(h => h.Button == holder.Button);
        if (!_held.Add(holder) || isHeldAlready) return;
        StopRepeat();
        // First: what the press does may end the repeat again.
        if (Repeats(holder.Button)) StartRepeat(holder.Button);
        Pressed?.Invoke(holder.Button, false);
    }

    private void Remove(Holder holder)
    {
        if (!_held.Remove(holder) || _held.Any(h => h.Button == holder.Button)) return;
        if (_repeat?.Button == holder.Button) StopRepeat();
        Released?.Invoke(holder.Button);
    }

    private void StartRepeat(PadButton button)
    {
        var isWaiting = 0; // with the UI thread busy, repeats would pile up and run on after the button was let go
        ITimer? timer = null;
        timer = time.CreateTimer(_ =>
        {
            if (Interlocked.Exchange(ref isWaiting, 1) == 1) return;
            post(() =>
            {
                Volatile.Write(ref isWaiting, 0);
                if (_repeat is { } repeat && repeat.Timer == timer) Pressed?.Invoke(button, true);
            });
        }, null, RepeatDelay, RepeatInterval);
        _repeat = (button, timer);
    }

    private void StopRepeat()
    {
        _repeat?.Timer.Dispose();
        _repeat = null;
    }
}
