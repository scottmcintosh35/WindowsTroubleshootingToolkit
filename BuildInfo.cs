using System;

namespace WindowsTroubleshootingToolkit;

internal static class BuildInfo
{
    internal static readonly string Version=typeof(BuildInfo).Assembly.GetName().Version!.ToString(3);
    internal static readonly string Agent="WindowsTroubleshootingToolkit/"+Version;
}
