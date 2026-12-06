using Cms.Plugin.Sdk.Services;

namespace EcomcxSeo;

/// <summary>
/// Which unpublished posts the current user may see in the keyword check. Uses only the SDK:
/// the capability family follows the core naming rule (post → *_posts, page → *_pages, other types → *_{type}).
/// A post type that shares another type's capability family gets the stricter per-type name, so the check fails closed.
/// </summary>
internal sealed class KeywordVisibility
{
    // Core capabilities a post type name must never borrow (core then uses the post capabilities)
    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "edit_users", "edit_others_users", "edit_themes", "edit_plugins", "edit_options", "edit_files",
    };

    public bool CanReadUnpublished(ICurrentUser user, KeywordCheck.Candidate post) => Allowed(user, post, CapabilitiesFor(post.Type));

    public bool IsPublic(string status) => status == "publish";

    internal static bool Allowed(ICurrentUser user, KeywordCheck.Candidate post, (string Edit, string EditOthers)? capabilities) =>
        capabilities is { } caps && user.Id is { } me && user.Can(caps.Edit, "post", post.Id) &&
            (post.AuthorId == me || user.Can(caps.EditOthers, "post", post.Id));

    internal static (string Edit, string EditOthers)? CapabilitiesFor(string type)
    {
        if (type == "post") return ("edit_posts", "edit_others_posts");
        if (type == "page") return ("edit_pages", "edit_others_pages");
        if (type.Length == 0) return null;
        var caps = ($"edit_{type}", $"edit_others_{type}");
        return Reserved.Contains(caps.Item1) || Reserved.Contains(caps.Item2) ? ("edit_posts", "edit_others_posts") : caps;
    }
}
