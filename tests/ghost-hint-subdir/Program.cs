using System;
using KingdomEnhancedMod;

var firstFolded = new Hint("PRICKLYPEAR");
var firstExact = new Hint("PricklyPear");
var secondExact = new Hint("PricklyPear");
var flail = new Hint("FlailOfAnubisHintEgypt");
Hint[] hints = { null, firstFolded, firstExact, secondExact, flail };

Hint Find(string path) => GhostHintSubdirPolicy.Find(hints, path, asset => asset.Name);

int assertions = 0;
void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    assertions++;
}

Check(ReferenceEquals(firstExact, Find("PricklyPear")), "first exact match wins over earlier folded and later exact duplicates");
Check(ReferenceEquals(firstFolded, Find("pricklypear")), "first case-insensitive match wins when casing cannot disambiguate");
Check(ReferenceEquals(firstFolded, Find("PRICKLYPEAR")), "an uppercase exact match keeps priority");
Check(ReferenceEquals(flail, Find("  Ghost/Egypt/WeaponOfPower/ FlailOfAnubisHintEgypt  ")), "directory prefix and padding are removed");
Check(ReferenceEquals(firstExact, Find(@"Ghost\Egypt\PricklyPear")), "backslash directory separators are accepted");
foreach (string missing in new[] { null, "", " \t ", "Ghost/Egypt/  ", "Unknown" })
    Check(Find(missing) == null, "missing names do not resolve");
Check(GhostHintSubdirPolicy.NameMatches("PricklyPear", " Ghost/Egypt/PricklyPear "), "previous asset matches a path");
Check(GhostHintSubdirPolicy.NameMatches("PricklyPear", "pricklypear"), "previous asset matches folded casing");
Check(!GhostHintSubdirPolicy.NameMatches("PricklyPear", "FlailOfAnubisHintEgypt"), "unrelated previous asset does not match");
Check(!GhostHintSubdirPolicy.NameMatches("PricklyPear", " "), "blank saved name cannot match");
Check(!GhostHintSubdirPolicy.NameMatches(null, null), "two missing names do not match");
Console.WriteLine($"PASS {assertions} assertions");

sealed record Hint(string Name);
