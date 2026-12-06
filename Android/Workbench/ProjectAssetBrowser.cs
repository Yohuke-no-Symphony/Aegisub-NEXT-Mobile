using System.Globalization;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class ProjectAssetBrowser
{
    private readonly Dictionary<string, JsonObject> folders;
    private readonly ILookup<string, JsonObject> children;

    internal ProjectAssetBrowser(JsonNode? library)
    {
        var names = StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);
        folders = library.Rows("folders").ToDictionary(folder => folder.Text("id"));
        children = folders.Values.OrderBy(folder => folder.Text("name"), names)
            .ToLookup(folder => folder.Text("parent"));
        var images = library.Rows("images").ToDictionary(image => image.Text("id"));
        var items = library.Rows("items").ToArray();
        Entries = items.Where(item => images.ContainsKey(item.Text("asset")))
            .Select(item => (Name: item.Text("name"), Item: (JsonObject?)item, Image: images[item.Text("asset")]))
            .OrderBy(entry => entry.Name, names).ToArray();
        var listed = items.Select(item => item.Text("asset")).ToHashSet();
        References = images.Values.Where(image => image.Flag("linked") && !listed.Contains(image.Text("id")))
            .Select(image => (Name: ReferenceName(image), Item: (JsonObject?)null, Image: image))
            .OrderBy(entry => entry.Name, names).ToArray();
    }

    private (string Name, JsonObject? Item, JsonObject Image)[] Entries { get; }
    private (string Name, JsonObject? Item, JsonObject Image)[] References { get; }

    internal JsonObject? Folder(string? id) => id is null ? null : folders.GetValueOrDefault(id);

    internal (string Name, JsonObject? Item, JsonObject Image)[] Find(string? folder, string search, bool references)
    {
        var entries = references ? References : Entries;
        if (search.Length == 0)
        {
            return entries.Where(entry => (string?)entry.Item?["parent"] == folder).ToArray();
        }
        return entries.Where(entry => CultureInfo.CurrentCulture.CompareInfo.IndexOf(entry.Name, search,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0).ToArray();
    }

    internal IEnumerable<(JsonObject Folder, int Depth, bool HasChildren)> Tree(HashSet<string> collapsed)
    {
        return Descendants("", 0);

        IEnumerable<(JsonObject Folder, int Depth, bool HasChildren)> Descendants(string parent, int depth)
        {
            foreach (var folder in children[parent])
            {
                var id = folder.Text("id");
                var hasChildren = children.Contains(id);
                yield return (folder, depth, hasChildren);
                if (hasChildren && !collapsed.Contains(id))
                {
                    foreach (var descendant in Descendants(id, depth + 1))
                    {
                        yield return descendant;
                    }
                }
            }
        }
    }

    internal string Path(JsonObject folder)
    {
        return string.Join(" / ", Ancestors(folder).Select(ancestor => ancestor.Text("name")).Reverse());
    }

    internal IEnumerable<(string Label, string? Id)> MoveTargets(JsonObject entry, bool isFolder, string rootLabel)
    {
        var parent = (string?)entry["parent"];
        var sourceId = entry.Text("id");
        if (parent is not null)
        {
            yield return (rootLabel, null);
        }
        foreach (var target in folders.Values.Where(folder => folder.Text("id") != parent)
                     .Where(folder => !isFolder || Ancestors(folder).All(ancestor => ancestor.Text("id") != sourceId))
                     .Select(folder => (Label: Path(folder), Id: folder.Text("id")))
                     .OrderBy(folder => folder.Label, StringComparer.Create(CultureInfo.CurrentCulture,
                         CompareOptions.IgnoreCase | CompareOptions.NumericOrdering)))
        {
            yield return target;
        }
    }

    private IEnumerable<JsonObject> Ancestors(JsonObject folder)
    {
        for (JsonObject? current = folder; current is not null; current = Folder((string?)current["parent"]))
        {
            yield return current;
        }
    }

    private static string ReferenceName(JsonObject image)
    {
        var file = image.Text("externalPath", image.Text("relativePath")).Replace('\\', '/');
        return System.IO.Path.GetFileName(file);
    }
}
