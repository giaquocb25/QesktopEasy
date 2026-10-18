using SimpleFences.Core.Geometry;
using SimpleFences.Core.Models;

namespace SimpleFences.Core.Automation;

public enum ProfileKind
{
    Work,
    Study,
    Personal,
    Custom,
}

/// <summary>Where a box or widget is, and whether it is shown, in one profile.</summary>
public sealed class ProfileItemState
{
    public PixelRect Bounds { get; set; }

    public bool IsCollapsed { get; set; }

    public bool IsHidden { get; set; }
}

/// <summary>
/// A named arrangement of the same boxes and widgets (e.g. Work: the work boxes shown, games hidden).
/// Switching profiles only moves, collapses or hides boxes: no file is ever moved and no box is deleted.
/// </summary>
public sealed class ProfileModel
{
    public const int MaxNameLength = 40;

    public string Id { get; set; } = BoxModel.NewId();

    public string Name { get; set; } = string.Empty;

    public ProfileKind Kind { get; set; } = ProfileKind.Custom;

    public Dictionary<string, ProfileItemState> Boxes { get; set; } = [];

    public Dictionary<string, ProfileItemState> Widgets { get; set; } = [];

    public ProfileModel Clone() => new()
    {
        Id = Id,
        Name = Name,
        Kind = Kind,
        Boxes = Boxes.ToDictionary(p => p.Key, p => Copy(p.Value)),
        Widgets = Widgets.ToDictionary(p => p.Key, p => Copy(p.Value)),
    };

    private static ProfileItemState Copy(ProfileItemState s) => new() { Bounds = s.Bounds, IsCollapsed = s.IsCollapsed, IsHidden = s.IsHidden };
}

public static class Profiles
{
    /// <summary>Stores the current arrangement in <paramref name="profile"/>.</summary>
    public static void Capture(ProfileModel profile, AppConfig config)
    {
        profile.Boxes = config.Boxes.ToDictionary(b => b.Id, b => new ProfileItemState { Bounds = b.Bounds, IsCollapsed = b.IsCollapsed, IsHidden = b.IsHidden });
        profile.Widgets = config.Widgets.ToDictionary(w => w.Id, w => new ProfileItemState { Bounds = w.Bounds, IsHidden = w.IsHidden });
    }

    /// <summary>
    /// Arranges boxes and widgets as stored in <paramref name="profile"/>. Ones the profile does not know (created
    /// since) stay where they are and are shown.
    /// </summary>
    public static void Apply(AppConfig config, ProfileModel profile)
    {
        foreach (var box in config.Boxes)
        {
            if (profile.Boxes.TryGetValue(box.Id, out var state))
            {
                box.Bounds = state.Bounds;
                box.IsCollapsed = state.IsCollapsed;
                box.IsHidden = state.IsHidden;
            }
            else
            {
                box.IsHidden = false;
            }
        }

        foreach (var widget in config.Widgets)
        {
            if (profile.Widgets.TryGetValue(widget.Id, out var state))
            {
                widget.Bounds = state.Bounds;
                widget.IsHidden = state.IsHidden;
            }
            else
            {
                widget.IsHidden = false;
            }
        }
    }

    /// <summary>The three ready-made profiles, each starting from the current arrangement.</summary>
    public static List<ProfileModel> CreateDefaults(AppConfig config, Func<ProfileKind, string> name)
    {
        var result = new List<ProfileModel>();
        foreach (var kind in new[] { ProfileKind.Work, ProfileKind.Study, ProfileKind.Personal })
        {
            var profile = new ProfileModel { Name = name(kind), Kind = kind };
            Capture(profile, config);
            result.Add(profile);
        }

        return result;
    }

    /// <summary>Switches from the active profile (saving its current arrangement first) to <paramref name="target"/>.</summary>
    public static void Switch(AppConfig config, ProfileModel target)
    {
        var settings = config.Settings;
        if (settings.Profiles.FirstOrDefault(p => p.Id == settings.ActiveProfileId) is { } current && current != target)
        {
            Capture(current, config);
        }

        Apply(config, target);
        settings.ActiveProfileId = target.Id;
    }
}
