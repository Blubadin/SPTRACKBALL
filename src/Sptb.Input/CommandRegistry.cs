namespace Sptb.Input;

/// <summary>Result of <see cref="CommandRegistry.TryRebindKey"/> and <see cref="CommandRegistry.Resolve(RebindAttempt, RebindChoice)"/>.</summary>
public enum RebindStatus
{
    /// <summary>The new key is in use.</summary>
    Applied = 1,

    /// <summary>The key is used by another command in a shared layer; the caller must answer with a <see cref="RebindChoice"/>.</summary>
    Conflict = 2,

    /// <summary>The request makes no sense (unknown command, slot or key; a key already on the same command).</summary>
    Invalid = 3,

    /// <summary>The caller chose Cancel.</summary>
    Cancelled = 4,

    /// <summary>The chosen answer could not be applied (not offered, would clash again, or the table changed meanwhile). Nothing changed.</summary>
    Rejected = 5,
}

/// <summary>The answer to a key clash (spec section 5: สลับ / แทนที่ / ยกเลิก).</summary>
public enum RebindChoice
{
    /// <summary>The other command takes the key this slot had.</summary>
    Swap = 1,

    /// <summary>The other command loses the key and is left without it.</summary>
    Replace = 2,

    /// <summary>Change nothing.</summary>
    Cancel = 3,
}

/// <summary>One binding that stands in the way of a rebind.</summary>
/// <param name="CommandId">The command that holds the key.</param>
/// <param name="Slot">Which of its keys it is.</param>
public sealed record ConflictingBinding(string CommandId, int Slot);

/// <summary>What <see cref="CommandRegistry.TryRebindKey"/> found. Hold on to it and pass it to <see cref="CommandRegistry.Resolve(RebindAttempt, RebindChoice)"/> after asking the user.</summary>
public sealed class RebindAttempt
{
    internal RebindAttempt(RebindStatus status, string message, string commandId, int slot, KeyChord chord, IReadOnlyList<ConflictingBinding> conflicts, bool canSwap, int revision)
    {
        Status = status;
        Message = message;
        CommandId = commandId;
        Slot = slot;
        Chord = chord;
        Conflicts = conflicts;
        CanSwap = canSwap;
        Revision = revision;
    }

    /// <summary>Applied, Conflict or Invalid.</summary>
    public RebindStatus Status { get; }

    /// <summary>English reason, for logs. The UI shows its own text.</summary>
    public string Message { get; }

    /// <summary>The command being rebound.</summary>
    public string CommandId { get; }

    /// <summary>The key slot being changed.</summary>
    public int Slot { get; }

    /// <summary>The requested key.</summary>
    public KeyChord Chord { get; }

    /// <summary>The bindings that hold the requested key (empty unless <see cref="Status"/> is Conflict).</summary>
    public IReadOnlyList<ConflictingBinding> Conflicts { get; }

    /// <summary>True when Swap may be offered: exactly one clash and this slot has a key to give back.</summary>
    public bool CanSwap { get; }

    internal int Revision { get; }
}

/// <summary>Outcome of answering a clash.</summary>
/// <param name="Status">Applied, Cancelled or Rejected.</param>
/// <param name="Message">English reason, for logs.</param>
public sealed record RebindResult(RebindStatus Status, string Message);

/// <summary>Two commands that want the same keyboard key in one layer.</summary>
/// <param name="Layer">The layer.</param>
/// <param name="Chord">The key.</param>
/// <param name="FirstCommandId">One command.</param>
/// <param name="SecondCommandId">The other.</param>
public sealed record KeyConflict(CommandLayer Layer, KeyChord Chord, string FirstCommandId, string SecondCommandId);

/// <summary>Two commands that want the same pad binding in one layer.</summary>
/// <param name="Layer">The layer.</param>
/// <param name="Chord">The pad binding.</param>
/// <param name="FirstCommandId">One command.</param>
/// <param name="SecondCommandId">The other.</param>
public sealed record PadConflict(CommandLayer Layer, PadChord Chord, string FirstCommandId, string SecondCommandId);

/// <summary>Result of <see cref="CommandRegistry.TryRebindPad"/>.</summary>
public enum PadRebindStatus
{
    /// <summary>The new pad binding is in use.</summary>
    Applied = 1,

    /// <summary>The binding is used by another command in a shared layer. Nothing changed (a pad binding is never taken from another command).</summary>
    Conflict = 2,

    /// <summary>The request makes no sense (unknown command, or a binding the pad cannot produce). Nothing changed.</summary>
    Invalid = 3,
}

/// <summary>What <see cref="CommandRegistry.TryRebindPad"/> did.</summary>
/// <param name="Status">Applied, Conflict or Invalid.</param>
/// <param name="ConflictCommandId">The command that already holds the binding in a shared layer (null unless Conflict).</param>
public sealed record PadRebindResult(PadRebindStatus Status, string? ConflictCommandId);

/// <summary>
/// The one table of commands (tagging spec section 1 and 5). Keyboard, pad and mouse all turn into these commands. UI-free; not thread-safe (use it
/// from the UI thread). The keyboard keys can be changed; a clash is never resolved silently.
/// </summary>
public sealed partial class CommandRegistry
{
    private readonly List<CommandDefinition> _commands;
    private readonly Dictionary<string, CommandDefinition> _byId;
    private Dictionary<string, List<KeyChord>> _keys;
    private Dictionary<string, PadChord?> _pads;

    private CommandRegistry(List<CommandDefinition> commands)
    {
        _commands = commands;
        _byId = commands.ToDictionary(c => c.Id, StringComparer.Ordinal);
        _keys = DefaultKeyMap(commands);
        _pads = DefaultPadMap(commands);
    }

    /// <summary>Counts every change of the pad table (T34). A <see cref="PadDispatcher"/> reads the table again when this moved.</summary>
    public int PadRevision { get; private set; }

    /// <summary>Counts every change of the key table. An old <see cref="RebindAttempt"/> is refused when this moved.</summary>
    public int Revision { get; private set; }

    /// <summary>All commands, in table order.</summary>
    public IReadOnlyList<CommandDefinition> Commands => _commands;

    /// <summary>The registry of the tagging spec section 5 with its default keys.</summary>
    public static CommandRegistry CreateDefault() => new(DefaultCommands());

    /// <summary>A registry from the given commands (tests and tools). Clashes are not refused here; <see cref="FindKeyConflicts"/> reports them.</summary>
    public static CommandRegistry Create(IEnumerable<CommandDefinition> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        var list = commands.ToList();
        var duplicate = list.GroupBy(c => c.Id, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null) throw new ArgumentException($"Duplicate command id {duplicate.Key}.", nameof(commands));
        return new CommandRegistry(list);
    }

    /// <summary>A command by id.</summary>
    /// <exception cref="KeyNotFoundException">No such command.</exception>
    public CommandDefinition Get(string id) => _byId.TryGetValue(id, out var command) ? command : throw new KeyNotFoundException($"No command {id}.");

    /// <summary>A command by id, or false.</summary>
    public bool TryGet(string id, out CommandDefinition? command) => _byId.TryGetValue(id, out command);

    /// <summary>The keyboard keys now bound to a command, in slot order (empty when it was left without one).</summary>
    public IReadOnlyList<KeyChord> KeysOf(string id) => _keys.TryGetValue(id, out var keys) ? keys.ToArray() : throw new KeyNotFoundException($"No command {id}.");

    /// <summary>Commands that have no keyboard key (after a Replace). Commands that only exist on the pad (the Present page, T34) never take a keyboard key and are not listed.</summary>
    public IReadOnlyList<string> UnboundCommandIds => _commands.Where(c => !IsPadOnly(c) && _keys[c.Id].Count == 0).Select(c => c.Id).ToArray();

    /// <summary>True for a command that is only read from the pad (its layers are only <see cref="CommandLayer.Present"/>): it has no keyboard key and none can be bound.</summary>
    public static bool IsPadOnly(CommandDefinition command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command.Layers.All(l => l == CommandLayer.Present);
    }

    /// <summary>The command a key means in a layer, or null. With a clash (only possible from <see cref="Create"/>) the first in table order wins.</summary>
    public CommandDefinition? Resolve(CommandLayer layer, KeyChord chord)
    {
        foreach (var command in _commands)
        {
            if (command.Layers.Contains(layer) && _keys[command.Id].Contains(chord)) return command;
        }

        return null;
    }

    /// <summary>Every pair of commands sharing a keyboard key in one layer (empty for a healthy table).</summary>
    public IReadOnlyList<KeyConflict> FindKeyConflicts() => FindKeyConflicts(_commands, _keys);

    /// <summary>Every pair of commands sharing a pad binding in one layer (empty for a healthy table).</summary>
    public IReadOnlyList<PadConflict> FindPadConflicts()
    {
        var result = new List<PadConflict>();
        foreach (var layer in Enum.GetValues<CommandLayer>())
        {
            var inLayer = _commands.Where(c => _pads[c.Id] is not null && c.Layers.Contains(layer)).ToList();
            for (var i = 0; i < inLayer.Count; i++)
            {
                for (var j = i + 1; j < inLayer.Count; j++)
                {
                    if (_pads[inLayer[i].Id] == _pads[inLayer[j].Id]) result.Add(new PadConflict(layer, _pads[inLayer[i].Id]!.Value, inLayer[i].Id, inLayer[j].Id));
                }
            }
        }

        return result;
    }

    /// <summary>The pad binding now used for a command (the spec default unless the user changed it, T34), or null when it has none.</summary>
    /// <exception cref="KeyNotFoundException">No such command.</exception>
    public PadChord? PadOf(string id) => _pads.TryGetValue(id, out var chord) ? chord : throw new KeyNotFoundException($"No command {id}.");

    /// <summary>Every command whose pad binding is <paramref name="chord"/> in <paramref name="layer"/> (empty or one for a healthy table).</summary>
    public IReadOnlyList<CommandDefinition> PadCommandsFor(CommandLayer layer, PadChord chord) =>
        [.. _commands.Where(c => c.Layers.Contains(layer) && _pads[c.Id] == chord)];

    /// <summary>
    /// Gives a command another pad binding (T34). A binding the pad cannot produce is Invalid; a binding another command already uses in a shared layer is a Conflict: nothing is
    /// taken from the other command, so no command is ever left without a pad binding (the OK / Cancel of a dialog and the way out of the picker and the mini pitch stay reachable).
    /// </summary>
    public PadRebindResult TryRebindPad(string commandId, PadChord chord)
    {
        ArgumentNullException.ThrowIfNull(commandId);
        if (!_byId.TryGetValue(commandId, out var command) || !chord.IsBindable) return new PadRebindResult(PadRebindStatus.Invalid, null);
        if (_pads[commandId] == chord) return new PadRebindResult(PadRebindStatus.Applied, null);
        foreach (var other in _commands)
        {
            if (other.Id != commandId && _pads[other.Id] == chord && other.Layers.Any(command.Layers.Contains))
            {
                return new PadRebindResult(PadRebindStatus.Conflict, other.Id);
            }
        }

        _pads[commandId] = chord;
        PadRevision++;
        return new PadRebindResult(PadRebindStatus.Applied, null);
    }

    /// <summary>Back to the pad bindings of the spec table.</summary>
    public void ResetPadToDefaults()
    {
        _pads = DefaultPadMap(_commands);
        PadRevision++;
    }

    /// <summary>Exports only the commands whose pad binding differs from <see cref="CommandDefinition.Pad"/>.</summary>
    public IReadOnlyDictionary<string, PadChord> ExportPadOverrides()
    {
        var overrides = new Dictionary<string, PadChord>(StringComparer.Ordinal);
        foreach (var command in _commands)
        {
            if (_pads[command.Id] is { } current && current != command.Pad) overrides[command.Id] = current;
        }

        return overrides;
    }

    /// <summary>
    /// Applies saved pad bindings on top of the defaults. The whole set is refused (returns false, nothing changes) when a binding cannot be produced by the pad or two commands
    /// would share one in a layer. A command id this version does not know is skipped.
    /// </summary>
    public bool ApplyPadOverrides(IReadOnlyDictionary<string, PadChord> overrides)
    {
        ArgumentNullException.ThrowIfNull(overrides);
        var candidate = DefaultPadMap(_commands);
        foreach (var (id, chord) in overrides)
        {
            if (!_byId.ContainsKey(id)) continue;
            if (!chord.IsBindable) return false;
            candidate[id] = chord;
        }

        if (FindPadConflicts(_commands, candidate).Count > 0) return false;
        _pads = candidate;
        PadRevision++;
        return true;
    }

    /// <summary>Back to the keys of the spec table.</summary>
    public void ResetToDefaults()
    {
        _keys = DefaultKeyMap(_commands);
        Revision++;
    }

    /// <summary>Exports only commands whose bound keys differ from <see cref="CommandDefinition.DefaultKeys"/> (including empty lists from Replace).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<KeyChord>> ExportKeyOverrides()
    {
        var overrides = new Dictionary<string, IReadOnlyList<KeyChord>>(StringComparer.Ordinal);
        foreach (var command in _commands)
        {
            var current = _keys[command.Id];
            if (!current.SequenceEqual(command.DefaultKeys))
            {
                overrides[command.Id] = current.ToArray();
            }
        }

        return overrides;
    }

    /// <summary>
    /// Applies saved key overrides on top of defaults. Rejects the entire override set (returns false without modifying the table) if applying it would
    /// introduce duplicate keys on a command or a conflict in any layer.
    /// </summary>
    public bool ApplyKeyOverrides(IReadOnlyDictionary<string, IReadOnlyList<KeyChord>> overrides)
    {
        ArgumentNullException.ThrowIfNull(overrides);
        var candidate = DefaultKeyMap(_commands);
        foreach (var (commandId, chords) in overrides)
        {
            if (!_byId.ContainsKey(commandId) || chords is null) continue;
            var cleaned = new List<KeyChord>(chords.Count);
            foreach (var chord in chords)
            {
                if (chord.IsBindable && !cleaned.Contains(chord)) cleaned.Add(chord);
            }

            candidate[commandId] = cleaned;
        }

        if (HasDuplicateOnOneCommand(candidate) || FindKeyConflicts(_commands, candidate).Count > 0)
        {
            return false;
        }

        _keys = candidate;
        Revision++;
        return true;
    }

    /// <summary>
    /// Changes one key of a command. <paramref name="slot"/> is the index of the key to replace, or the number of keys it has now to add one.
    /// A free key is applied at once. A key held by another command in a shared layer returns <see cref="RebindStatus.Conflict"/> and changes nothing;
    /// answer with <see cref="Resolve(RebindAttempt, RebindChoice)"/>.
    /// </summary>
    public RebindAttempt TryRebindKey(string commandId, int slot, KeyChord chord)
    {
        ArgumentNullException.ThrowIfNull(commandId);
        RebindAttempt Fail(string why) => new(RebindStatus.Invalid, why, commandId, slot, chord, [], false, Revision);

        if (!_byId.TryGetValue(commandId, out var command)) return Fail("Unknown command.");
        if (IsPadOnly(command)) return Fail("This command is only read from the pad.");
        var keys = _keys[commandId];
        if (slot < 0 || slot > keys.Count) return Fail("Key slot out of range.");
        if (!chord.IsBindable) return Fail("This key cannot be bound.");
        if (slot < keys.Count && keys[slot] == chord) return new RebindAttempt(RebindStatus.Applied, "Unchanged.", commandId, slot, chord, [], false, Revision);
        if (keys.Contains(chord)) return Fail("The command already has this key.");

        var conflicts = FindBindings(command, chord);
        if (conflicts.Count == 0)
        {
            if (slot == keys.Count) keys.Add(chord);
            else keys[slot] = chord;
            Revision++;
            return new RebindAttempt(RebindStatus.Applied, "Applied.", commandId, slot, chord, [], false, Revision);
        }

        return new RebindAttempt(RebindStatus.Conflict, "The key is used by another command.", commandId, slot, chord, conflicts,
            slot < keys.Count && conflicts.Count == 1, Revision);
    }

    /// <summary>Carries out the user's answer to a clash. Nothing changes unless the result is Applied.</summary>
    public RebindResult Resolve(RebindAttempt attempt, RebindChoice choice)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        if (choice == RebindChoice.Cancel) return new RebindResult(RebindStatus.Cancelled, "Cancelled.");
        if (attempt.Status != RebindStatus.Conflict) return new RebindResult(RebindStatus.Rejected, "There is no clash to answer.");
        if (attempt.Revision != Revision) return new RebindResult(RebindStatus.Rejected, "The key table changed since the attempt; try again.");

        var map = _keys.ToDictionary(p => p.Key, p => new List<KeyChord>(p.Value), StringComparer.Ordinal);
        var mine = map[attempt.CommandId];
        if (choice == RebindChoice.Swap)
        {
            if (!attempt.CanSwap) return new RebindResult(RebindStatus.Rejected, "Swap is not possible here.");
            var other = attempt.Conflicts[0];
            map[other.CommandId][other.Slot] = mine[attempt.Slot];
            mine[attempt.Slot] = attempt.Chord;
        }
        else
        {
            foreach (var other in attempt.Conflicts.OrderByDescending(c => c.Slot)) map[other.CommandId].RemoveAt(other.Slot);
            if (attempt.Slot == mine.Count) mine.Add(attempt.Chord);
            else mine[attempt.Slot] = attempt.Chord;
        }

        if (HasDuplicateOnOneCommand(map) || FindKeyConflicts(_commands, map).Count > 0)
        {
            return new RebindResult(RebindStatus.Rejected, "The result would put two commands on one key; nothing changed.");
        }

        _keys = map;
        Revision++;
        return new RebindResult(RebindStatus.Applied, "Applied.");
    }

    private List<ConflictingBinding> FindBindings(CommandDefinition mine, KeyChord chord)
    {
        var found = new List<ConflictingBinding>();
        foreach (var other in _commands)
        {
            if (other.Id == mine.Id || !other.Layers.Any(mine.Layers.Contains)) continue;
            var keys = _keys[other.Id];
            for (var i = 0; i < keys.Count; i++)
            {
                if (keys[i] == chord) found.Add(new ConflictingBinding(other.Id, i));
            }
        }

        return found;
    }

    private static bool HasDuplicateOnOneCommand(Dictionary<string, List<KeyChord>> map) => map.Values.Any(keys => keys.Distinct().Count() != keys.Count);

    private static List<KeyConflict> FindKeyConflicts(List<CommandDefinition> commands, Dictionary<string, List<KeyChord>> map)
    {
        var result = new List<KeyConflict>();
        foreach (var layer in Enum.GetValues<CommandLayer>())
        {
            var inLayer = commands.Where(c => c.Layers.Contains(layer)).ToList();
            for (var i = 0; i < inLayer.Count; i++)
            {
                for (var j = i + 1; j < inLayer.Count; j++)
                {
                    foreach (var chord in map[inLayer[i].Id].Intersect(map[inLayer[j].Id])) result.Add(new KeyConflict(layer, chord, inLayer[i].Id, inLayer[j].Id));
                }
            }
        }

        return result;
    }

    private static Dictionary<string, PadChord?> DefaultPadMap(List<CommandDefinition> commands) =>
        commands.ToDictionary(c => c.Id, c => c.Pad, StringComparer.Ordinal);

    private static List<PadConflict> FindPadConflicts(List<CommandDefinition> commands, Dictionary<string, PadChord?> map)
    {
        var result = new List<PadConflict>();
        foreach (var layer in Enum.GetValues<CommandLayer>())
        {
            var inLayer = commands.Where(c => map[c.Id] is not null && c.Layers.Contains(layer)).ToList();
            for (var i = 0; i < inLayer.Count; i++)
            {
                for (var j = i + 1; j < inLayer.Count; j++)
                {
                    if (map[inLayer[i].Id] == map[inLayer[j].Id]) result.Add(new PadConflict(layer, map[inLayer[i].Id]!.Value, inLayer[i].Id, inLayer[j].Id));
                }
            }
        }

        return result;
    }

    private static Dictionary<string, List<KeyChord>> DefaultKeyMap(List<CommandDefinition> commands) =>
        commands.ToDictionary(c => c.Id, c => c.DefaultKeys.ToList(), StringComparer.Ordinal);
}
