using System.Collections.Generic;
using Range = SemanticVersioning.Range;
using Version = SemanticVersioning.Version;
using SPTarkov.Server.Core.Models.Spt.Mod;

namespace Akula.Server;

public record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.lovedoctor.akula";
    public string Name { get; init; } = "Akula";
    public string Author { get; init; } = "lovedoctor";
    public List<string>? Contributors { get; init; } = new() { "Harry" };
    public Version Version { get; init; } = new(typeof(ModMetadata).Assembly.GetName().Version!.ToString(3));
    public Range SptVersion { get; init; } = new("~4.1.0");
    public bool HasPrepatcher { get; init; }
    public List<string>? Incompatibilities { get; init; } = new();
    public Dictionary<string, Range>? ModDependencies { get; init; } = new()
    {
        { "com.wtt.commonlib", new Range("~3.0.0") },
        // 1.2.61 (lovedoctor): GigaBeef and the French bakery baguette (quest and weekly rewards) are its items.
        { "com.wtt.contentbackport", new Range("~2.0.0") }
    };
    public string? Url { get; init; } = "https://sp-mod.com/";
    public string License { get; init; } = "MIT";
}
