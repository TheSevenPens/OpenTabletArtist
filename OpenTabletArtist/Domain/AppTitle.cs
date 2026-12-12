namespace OpenTabletArtist.Domain;

/// <summary>
/// The main window's title. A development build says so, "OpenTabletArtist (dev)", so it is never mistaken for
/// the released app; a released build is the bare name.
/// </summary>
/// <remarks>
/// A development build is a Debug one. Every release is published Release by the release workflow, and running
/// from the repository's bin\Debug is how the app is developed. A Release build made locally reads as
/// released, which is what it is built to be.
/// </remarks>
public static class AppTitle
{
    public const string Name = "OpenTabletArtist";

    public static bool IsDevBuild =>
#if DEBUG
        true;
#else
        false;
#endif

    public static string For(bool devBuild) => devBuild ? Name + " (dev)" : Name;
}
