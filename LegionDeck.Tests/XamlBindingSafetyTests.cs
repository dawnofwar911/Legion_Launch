using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace LegionDeck.Tests;

/// <summary>
/// Guards against a crash class that only shows up on device: x:Bind converts a string to an
/// ImageSource with XamlBindingHelper.ConvertValue, which throws ArgumentException("value") for
/// null or "" (Home crashed on every start, 30 Nov 2026). Image sources must bind to an
/// ImageSource-typed property instead.
/// </summary>
public class XamlBindingSafetyTests
{
    private static readonly string RepoRoot = FindRepoRoot();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LegionDeck.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("LegionDeck.sln not found");
    }

    private static readonly Regex ImageBinding = new(
        @"<(?<el>Image|ImageBrush|PersonPicture)\b[^>]*?\b(?<attr>Source|ImageSource|ProfilePicture)=""\{x:Bind\s+(?<path>[A-Za-z0-9_.]+)[\s,}]",
        RegexOptions.Singleline);
    private static readonly Regex DataType = new(@"x:DataType=""\w+:(?<type>\w+)""");
    private static readonly Regex XClass = new(@"x:Class=""[\w.]+\.(?<type>\w+)""");

    private static Dictionary<string, string>? _sources;
    private static Dictionary<string, string> AllSources() => _sources ??= Directory
        .EnumerateFiles(RepoRoot, "*.cs", SearchOption.AllDirectories)
        .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
        .ToDictionary(f => f, File.ReadAllText);

    /// <summary>The declared type of a property on a class or any of its base classes in the repo, or null.</summary>
    private static string? PropertyType(string className, string property, int depth = 0)
    {
        if (depth > 5) return null;
        foreach (var src in AllSources().Values)
        {
            var cls = Regex.Match(src, $@"\bclass\s+{className}\b(\s*:\s*(?<base>[\w.]+))?");
            if (!cls.Success) continue;
            var prop = Regex.Match(src, $@"public\s+(?:override\s+|virtual\s+|new\s+)?(?<type>[\w.<>?]+)\s+{property}\s*(\{{|=>)");
            if (prop.Success) return prop.Groups["type"].Value;
            if (cls.Groups["base"].Success) return PropertyType(cls.Groups["base"].Value.Split('.').Last(), property, depth + 1);
        }
        return null;
    }

    public static IEnumerable<object[]> ImageBindings()
    {
        foreach (var xaml in Directory.EnumerateFiles(Path.Combine(RepoRoot, "LegionDeck.GUI"), "*.xaml", SearchOption.AllDirectories)
                                      .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
        {
            var text = File.ReadAllText(xaml);
            foreach (Match m in ImageBinding.Matches(text))
            {
                var before = text[..m.Index];
                var dt = DataType.Matches(before).LastOrDefault();
                var owner = dt?.Groups["type"].Value ?? XClass.Match(text).Groups["type"].Value;
                var line = before.Count(c => c == '\n') + 1;
                yield return new object[] { $"{Path.GetFileName(xaml)}:{line}", owner, m.Groups["path"].Value };
            }
        }
    }

    [Theory]
    [MemberData(nameof(ImageBindings))]
    public void ImageSourceIsNotBoundToAString(string where, string owner, string property)
    {
        // Dotted paths (Item.CoverImage in the shared tile controls): walk each segment's type.
        var parts = property.Split('.');
        for (int i = 0; i < parts.Length - 1 && owner != null; i++)
            owner = PropertyType(owner, parts[i])?.TrimEnd('?').Split('.').Last()!;
        property = parts[^1];
        var type = owner == null ? null : PropertyType(owner, property);
        Assert.False(type == null, $"{where}: couldn't find {owner}.{property}");
        Assert.False(type is "string" or "string?" or "String" or "System.String",
            $"{where}: Image source bound to string {owner}.{property}. Bind an ImageSource property instead (null/\"\" strings crash x:Bind).");
    }

    [Fact]
    public void ScannerFindsTheTileBindings() => Assert.NotEmpty(ImageBindings());

    // Proves the type lookup works, so the theory above can't pass by finding nothing.
    [Fact]
    public void LookupSeesStringProperties() => Assert.Equal("string", PropertyType("SteamWishlistItem", "ImgCapsule"));
}
