using System.Text.RegularExpressions;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Cards;

namespace Chronoskimmer.ChronoskimmerCode.UI;

// Apply the seam to the card's own draw calls. The portrait already uses a
// CanvasGroup for some afflictions, so wrapping the grid in another loses its artwork.
internal sealed class ScrySeamFade(bool upper)
{
    private sealed record AppliedMaterial(Material? Original, ShaderMaterial Faded, bool UsedParent);
    private static readonly Dictionary<Shader, Shader?> ShaderVariants = [];
    private readonly Dictionary<CanvasItem, AppliedMaterial> _applied = [];
    private readonly HashSet<CanvasItem> _visible = [];
    private ShaderMaterial? _plainFade;
    private float _seam = float.NaN;
    private readonly List<ulong> _cards = [];
    private readonly HashSet<ShaderMaterial> _materials = [];
    private int _movesSinceVisit;

    private const string FadeUniforms = """
        uniform bool chronoskimmer_scry_upper;
        uniform float chronoskimmer_scry_seam;
        """;

    private const string FadeAlpha = """
        float chronoskimmer_side = chronoskimmer_scry_upper
            ? chronoskimmer_scry_seam - SCREEN_UV.y : SCREEN_UV.y - chronoskimmer_scry_seam;
        float chronoskimmer_fade = smoothstep(0.0, 0.042, chronoskimmer_side);
        COLOR.a *= chronoskimmer_fade;
        """;

    private static readonly Shader Plain = new()
    {
        Code = "shader_type canvas_item;\n" + FadeUniforms + "\nvoid fragment() {\n" + FadeAlpha + "\n}"
    };

    private static readonly Shader CanvasGroupDefault = new()
    {
        Code = """
            shader_type canvas_item;
            render_mode unshaded;
            uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_nearest;
            """ + "\n" + FadeUniforms + "\n" + """
            void fragment() {
                vec4 group_color = textureLod(screen_texture, SCREEN_UV, 0.0);
                if (group_color.a > 0.0001) group_color.rgb /= group_color.a;
                COLOR *= group_color;
            """ + "\n" + FadeAlpha + "\n}"
    };

    internal void Refresh(NCardGrid grid)
    {
        var viewport = grid.GetViewportRect();
        if (viewport.Size.Y <= 0) return;
        var rect = grid.GetGlobalRect();
        float seam = ((upper ? rect.End.Y : rect.Position.Y) - viewport.Position.Y) / viewport.Size.Y;
        bool moved = seam != _seam;
        // Walking every card's nodes each frame made opening Scry stutter. Revisit only when the seam
        // moves or the grid shows different card nodes.
        bool changed = false;
        int index = 0;
        foreach (var holder in grid.CurrentlyDisplayedCardHolders)
        {
            ulong id = holder.CardNode is { } node ? node.GetInstanceId() : 0;
            if (index < _cards.Count && _cards[index] == id) { index++; continue; }
            changed = true;
            if (index < _cards.Count) _cards[index] = id;
            else _cards.Add(id);
            index++;
        }
        if (index != _cards.Count)
        {
            changed = true;
            _cards.RemoveRange(index, _cards.Count - index);
        }
        if (!moved && !changed && _applied.Count > 0) return;
        _seam = seam;
        if (moved) _plainFade?.SetShaderParameter("chronoskimmer_scry_seam", seam);
        // Playtest 23: Scry still froze while the grid opened or scrolled, because every seam move walked
        // every card's node tree. A move now only updates the materials. The tree is walked when the shown
        // cards change, and every 30 moves so a material the game replaced is faded again.
        if (!changed && _applied.Count > 0 && ++_movesSinceVisit < 30)
        {
            foreach (var material in _materials)
                if (material != _plainFade) material.SetShaderParameter("chronoskimmer_scry_seam", seam);
            return;
        }
        _movesSinceVisit = 0;
        _visible.Clear();
        foreach (var holder in grid.CurrentlyDisplayedCardHolders)
            if (holder.CardNode is { Model: { Affliction: null } } card) Visit(card, moved);

        foreach (var item in _applied.Keys.Where(item => !_visible.Contains(item)).ToArray())
            Restore(item);
        _materials.Clear();
        foreach (var applied in _applied.Values) _materials.Add(applied.Faded);
    }

    private void Visit(Node node, bool moved)
    {
        if (node is CanvasGroup group)
        {
            Apply(group, moved);
            return;
        }

        if (node is TextureRect or Label or RichTextLabel or NinePatchRect or ColorRect or Sprite2D
            or AnimatedSprite2D or Polygon2D or Panel or PanelContainer)
            Apply((CanvasItem)node, moved);

        foreach (var child in node.GetChildren()) Visit(child, moved);
    }

    private void Apply(CanvasItem item, bool moved)
    {
        _visible.Add(item);
        if (_applied.TryGetValue(item, out var existing) && item.Material == existing.Faded)
        {
            if (moved && existing.Faded != _plainFade)
                existing.Faded.SetShaderParameter("chronoskimmer_scry_seam", _seam);
            return;
        }

        // Game code can replace an affliction material between frames.
        if (existing is not null)
        {
            item.UseParentMaterial = existing.UsedParent;
            _applied.Remove(item);
        }
        Material? original = item.Material;
        if (item.UseParentMaterial && item.GetParent() is CanvasItem parent && _applied.ContainsKey(parent)) return;
        var shader = original is ShaderMaterial material && material.Shader is { } native
            ? VariantFor(native) : item is CanvasGroup ? CanvasGroupDefault : Plain;
        if (shader is null) return;
        var fade = shader == Plain ? _plainFade ??= new ShaderMaterial { Shader = shader }
            : new ShaderMaterial { Shader = shader };
        if (original is ShaderMaterial nativeMaterial && nativeMaterial.Shader is { } originalShader)
            foreach (var uniform in originalShader.GetShaderUniformList())
            {
                string name = uniform.AsGodotDictionary()["name"].AsString();
                Variant value = nativeMaterial.GetShaderParameter(name);
                if (value.VariantType != Variant.Type.Nil) fade.SetShaderParameter(name, value);
            }
        fade.SetShaderParameter("chronoskimmer_scry_upper", upper);
        fade.SetShaderParameter("chronoskimmer_scry_seam", _seam);
        _applied.Add(item, new(original, fade, item.UseParentMaterial));
        item.UseParentMaterial = false;
        item.Material = fade;
    }

    private static Shader? VariantFor(Shader original)
    {
        if (ShaderVariants.TryGetValue(original, out var cached)) return cached;
        string code = original.Code;
        var fragment = Regex.Match(code, @"\bvoid\s+fragment\s*\(\s*\)\s*\{");
        int end = fragment.Index + fragment.Length;
        int depth = 1;
        while (fragment.Success && end < code.Length && depth > 0)
        {
            if (code[end] == '{') depth++;
            if (code[end] == '}') depth--;
            end++;
        }
        string fade = FadeAlpha + (code.Contains("blend_premul_alpha", StringComparison.Ordinal)
            ? "\nCOLOR.rgb *= chronoskimmer_fade;" : "");
        Shader? shader = fragment.Success && depth == 0
            ? new Shader { Code = code.Insert(end - 1, "\n" + fade).Insert(fragment.Index, FadeUniforms + "\n") }
            : null;
        ShaderVariants.Add(original, shader);
        return shader;
    }

    internal void Clear()
    {
        foreach (var item in _applied.Keys.ToArray()) Restore(item);
        _visible.Clear();
        _cards.Clear();
        _materials.Clear();
        _movesSinceVisit = 0;
    }

    private void Restore(CanvasItem item)
    {
        var original = _applied[item];
        _applied.Remove(item);
        if (!GodotObject.IsInstanceValid(item) || item.Material != original.Faded) return;
        item.Material = original.Original;
        item.UseParentMaterial = original.UsedParent;
    }
}
