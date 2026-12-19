// Shared by the desktop app and both plugin builds. Keep the permission checks
// intact until both the grid and character antenna paths can be verified in SE2.
internal static class RemoteGridFeature
{
    internal static bool Available => false;
}
