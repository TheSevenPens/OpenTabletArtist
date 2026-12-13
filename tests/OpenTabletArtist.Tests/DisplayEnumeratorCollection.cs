using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>
/// Serializes every test class that touches the global display-enumeration seam (#729).
///
/// <c>DisplayEnumerator.Use()</c> installs a process-wide override, and xUnit runs test <b>classes</b> in
/// parallel — so a class that installs a fake races any class that enumerates while it is installed. Both
/// sides can lose: the seam test sees its fake called more times than it called it, and the other class
/// gets the fake's monitors instead of the machine's.
///
/// Note this is not a race <em>within</em> a class. Tests in one class already run sequentially, so
/// putting a collection on the seam test alone — the obvious reading of the flake — would change nothing.
/// The other party has to join too.
///
/// <b>If you write a test that constructs <c>TabletDetailViewModel</c>, pass it a display list</b>
/// (<c>displays: () => []</c>, or the displays the test needs). Without one its constructor calls
/// <c>DisplayEnumerator.Enumerate()</c>, which is easy to miss because nothing in the test mentions displays,
/// and the class then has to join this collection. The editor has taken the list as a parameter since #751.
/// </summary>
[CollectionDefinition(Name)]
public sealed class DisplayEnumeratorCollection
{
    public const string Name = "DisplayEnumerator";
}
