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
// the game's own exhaust effect (NCardExhaustVfx), held part of the way through its course instead of running to the
// end.
//
// The effect burns a copy of the top card, made the same way as the preview card (outside the game's card pool), so
// the real preview card is never reparented or freed by the effect: it keeps its hover, clicks and shortcuts. While
// the effect shows, the real card is hidden.
//
// Playtest 32-1:
// - No more swinging between 10% and 30%: the effect particles keep coming by themselves, so it goes from 0 to 10%
//   and stays there.
// - The effect plays at 50% speed (its particles and the ramp) and at 80% opacity (its particles).
// - It used to stay where it started when the card moved. The copy was moved to follow the card, but the effect and
//   its particles weren't. Now the whole effect is moved so the copy lies over the real card, and the copy keeps its
//   place inside the effect.
// - While the player drags the top card (or Shape Reality holds it), the effect is hidden and the real card shows.
//   It comes back when the card is put back, and starts again for a new top card.
// - This node is no longer inside the topdeck preview (DrawPileReadout), so it takes no part in its layout.
internal sealed partial class CarpeDiemBurn : Control
{
    private const float Speed = 0.5f;
    private const float RampSeconds = 0.4f / Speed;
    private const float Hold = 0.1f;
    private const float ParticleOpacity = 0.8f;

    private Player? _player;
    private Func<NHandCardHolder?>? _top;
    private NCardExhaustVfx? _vfx;
    private NCard? _copy;
    private NCard? _hidden;
    private CardModel? _model;
    private Color _hiddenModulate = Colors.White;
    private double _started;
    private bool _logged;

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
            || card.Model is not { } model || !IsVisibleInTree() || !holder.IsVisibleInTree())
        {
            Clear();
            return;
        }
        if (DrawPileCardPlay.IsBeingPlayed(holder) || RealityCardPin.IsPinned(holder))
        {
            // Moved by the player: show the real card and hide the effect until the card is put back.
            Reveal();
            if (_vfx is not null && GodotObject.IsInstanceValid(_vfx)) _vfx.Visible = false;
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
            // The same top card got a new preview node (or was put back): keep the effect, without starting it again.
            Reveal();
            HideCard(card);
        }

        // The real card stays in place (and clickable) but invisible; the burning copy takes its place on screen.
        if (card.Modulate.A > 0) card.Modulate = new Color(card.Modulate, 0);
        if (!_vfx!.Visible) _vfx.Visible = true;
        Follow(card);
        _vfx.SetProgress(Progress(Time.GetTicksMsec() / 1000.0 - _started));
    }

    // 0 to 10% in RampSeconds, then it stays at 10%.
    private static float Progress(double seconds)
        => seconds >= RampSeconds ? Hold : Hold * (float)(seconds / RampSeconds);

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
        vfx.PivotOffset = Vector2.Zero;
        vfx.SetParticlesPlaying(true);
        vfx.SetProgress(0);
        foreach (var particles in Descendants<GpuParticles2D>(vfx)) particles.SpeedScale = Speed;
        foreach (var particles in Descendants<CpuParticles2D>(vfx)) particles.SpeedScale = Speed;
        if (vfx._particlesContainer is { } effect && GodotObject.IsInstanceValid(effect))
            effect.Modulate = new Color(effect.Modulate, ParticleOpacity);
        _vfx = vfx;
        _copy = copy;
        _model = model;
        HideCard(card);
        _started = Time.GetTicksMsec() / 1000.0;
        return true;
    }

    private static IEnumerable<T> Descendants<T>(Node node) where T : Node
    {
        foreach (var child in node.GetChildren())
        {
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private void HideCard(NCard card)
    {
        _hidden = card;
        _hiddenModulate = card.Modulate.A > 0 ? card.Modulate : new Color(card.Modulate, 1);
    }

    private void Reveal()
    {
        if (_hidden is not null && GodotObject.IsInstanceValid(_hidden)) _hidden.Modulate = _hiddenModulate;
        _hidden = null;
    }

    // Moves the whole effect (copy, erosion and particles together) so the copy lies exactly over the real card, which
    // moves and grows when it is hovered or arranged. The copy's place inside the effect is left as the effect made it.
    private void Follow(NCard card)
    {
        if (_copy is null || _vfx is null) return;
        var wanted = card.GetGlobalTransform();
        var copy = _copy.GetGlobalTransform();
        var effect = _vfx.GetGlobalTransform();
        var moved = wanted * copy.AffineInverse() * effect;
        var local = GetGlobalTransform().AffineInverse() * moved;
        if (!_logged)
        {
            _logged = true;
            MainFile.Logger.Info($"Carpe Diem burn: card at {wanted.Origin} (scale {wanted.Scale}), copy at {copy.Origin} "
                + $"(scale {copy.Scale}), effect at {effect.Origin}; the effect is moved by {moved.Origin - effect.Origin}.");
        }
        if (!_vfx.Position.IsEqualApprox(local.Origin)) _vfx.Position = local.Origin;
        if (!Mathf.IsEqualApprox(_vfx.Rotation, local.Rotation)) _vfx.Rotation = local.Rotation;
        if (!_vfx.Scale.IsEqualApprox(local.Scale)) _vfx.Scale = local.Scale;
    }

    private void Clear()
    {
        Reveal();
        if (_vfx is not null && GodotObject.IsInstanceValid(_vfx)) _vfx.QueueFree();
        if (_copy is not null && GodotObject.IsInstanceValid(_copy) && !_copy.IsQueuedForDeletion()) _copy.QueueFree();
        _vfx = null;
        _copy = null;
        _model = null;
    }
}
