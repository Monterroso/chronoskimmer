using Chronoskimmer.ChronoskimmerCode.Powers;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Vfx.Cards;

namespace Chronoskimmer.ChronoskimmerCode.UI;

// Playtest 32: while Carpe Diem is in play, the topdeck preview (the card it will exhaust at the end of the turn) plays
// the game's own exhaust effect (NCardExhaustVfx), held between 10% and 30% of its course instead of running to the
// end. When Carpe Diem is first played, and whenever the top card changes, the effect first goes from 0 to 10%, then
// oscillates between 10% and 30%.
//
// The effect burns a copy of the top card, made the same way as the preview card (outside the game's card pool), so
// the real preview card is never reparented or freed by the effect: it keeps its hover, clicks and shortcuts. While
// the effect shows, the real card is hidden and the copy follows its position and scale every frame.
internal sealed partial class CarpeDiemBurn : Control
{
    private const float RampSeconds = 0.4f;
    private const float OscillationHz = 0.5f;
    private const float Low = 0.1f, High = 0.3f;

    private Player? _player;
    private Func<NHandCardHolder?>? _top;
    private NCardExhaustVfx? _vfx;
    private NCard? _copy;
    private NCard? _hidden;
    private CardModel? _model;
    private Color _hiddenModulate = Colors.White;
    private double _started;

    internal static CarpeDiemBurn Create(Player player, Func<NHandCardHolder?> top) => new()
    {
        Name = "ChronoskimmerCarpeDiemBurn", MouseFilter = MouseFilterEnum.Ignore, _player = player, _top = top
    };

    public override void _Process(double delta)
    {
        try { Refresh(); }
        catch (Exception error)
        {
            Clear();
            MainFile.Logger.Warn($"Could not play Carpe Diem's exhaust effect on the topdeck preview: {error.Message}");
            SetProcess(false);
        }
    }

    public override void _ExitTree() => Clear();

    private void Refresh()
    {
        var power = _player?.Creature.GetPower<CheatTimePower>();
        var holder = _top?.Invoke();
        if (power is not { Amount: > 0 } || holder?.CardNode is not { } card || !GodotObject.IsInstanceValid(card)
            || card.Model is not { } model || !IsVisibleInTree())
        {
            Clear();
            return;
        }
        if (model != _model || _vfx is null || !GodotObject.IsInstanceValid(_vfx)
            || _copy is null || !GodotObject.IsInstanceValid(_copy))
        {
            if (model == _model && _model is not null)
            {
                // The effect ended by itself (it played to the end and freed itself): don't start it over every frame.
                Clear();
                MainFile.Logger.Warn("Carpe Diem: the game's exhaust effect ended on its own; it is turned off for this combat.");
                SetProcess(false);
                return;
            }
            Clear();
            if (!Start(card, model)) { SetProcess(false); return; }
        }
        else if (card != _hidden)
        {
            // The same top card got a new preview node: keep the effect where it is, without starting it again.
            if (_hidden is not null && GodotObject.IsInstanceValid(_hidden)) _hidden.Modulate = _hiddenModulate;
            HideCard(card);
        }

        // The real card stays in place (and clickable) but invisible; the burning copy takes its place on screen.
        if (card.Modulate.A > 0) card.Modulate = new Color(card.Modulate, 0);
        Follow(card);
        _vfx!.SetProgress(Progress(Time.GetTicksMsec() / 1000.0 - _started));
    }

    // 0 to 10% in RampSeconds, then a smooth oscillation between 10% and 30%.
    private static float Progress(double seconds)
    {
        if (seconds < RampSeconds) return Low * (float)(seconds / RampSeconds);
        double t = seconds - RampSeconds;
        return Low + (High - Low) * 0.5f * (1 - MathF.Cos((float)(t * OscillationHz * Math.Tau)));
    }

    private bool Start(NCard card, CardModel model)
    {
        if (CombatCardPreview.Create(model) is not { } copy) return false;
        // The copy is in the tree before the effect takes it, as a card on the table would be.
        AddChild(copy);
        copy.UpdateVisuals(PileType.Draw, CardPreviewMode.None);
        copy.GlobalPosition = card.GlobalPosition;
        if (NCardExhaustVfx.Create(copy) is not { } vfx)
        {
            copy.QueueFree();
            MainFile.Logger.Warn("Carpe Diem: the game's exhaust effect could not be created.");
            return false;
        }
        AddChild(vfx);
        // The effect normally moves the card into its own container when it enters the tree. If it didn't, do it here
        // so its erosion material reaches the card.
        if (copy.GetParent() == this && vfx._cardParentContainer is { } container && GodotObject.IsInstanceValid(container))
            copy.Reparent(container, keepGlobalTransform: true);
        vfx.SetParticlesPlaying(true);
        vfx.SetProgress(0);
        _vfx = vfx;
        _copy = copy;
        _model = model;
        HideCard(card);
        _started = Time.GetTicksMsec() / 1000.0;
        return true;
    }

    private void HideCard(NCard card)
    {
        _hidden = card;
        _hiddenModulate = card.Modulate.A > 0 ? card.Modulate : new Color(card.Modulate, 1);
    }

    // Keeps the copy over the real card, which moves and grows when it is hovered or arranged.
    private void Follow(NCard card)
    {
        if (_copy is null || _vfx is null) return;
        var target = card.GetGlobalTransform();
        var parent = _copy.GetParent() is CanvasItem item ? item.GetGlobalTransform() : Transform2D.Identity;
        var parentScale = parent.Scale;
        var scale = target.Scale;
        if (Math.Abs(parentScale.X) > 0.0001f && Math.Abs(parentScale.Y) > 0.0001f)
            scale = new Vector2(scale.X / parentScale.X, scale.Y / parentScale.Y);
        if (!_copy.Scale.IsEqualApprox(scale)) _copy.Scale = scale;
        _copy.Rotation = target.Rotation - parent.Rotation;
        if (!_copy.GlobalPosition.IsEqualApprox(target.Origin)) _copy.GlobalPosition = target.Origin;
    }

    private void Clear()
    {
        if (_hidden is not null && GodotObject.IsInstanceValid(_hidden)) _hidden.Modulate = _hiddenModulate;
        _hidden = null;
        if (_vfx is not null && GodotObject.IsInstanceValid(_vfx)) _vfx.QueueFree();
        if (_copy is not null && GodotObject.IsInstanceValid(_copy) && !_copy.IsQueuedForDeletion()) _copy.QueueFree();
        _vfx = null;
        _copy = null;
        _model = null;
    }
}
