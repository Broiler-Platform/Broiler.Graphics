using System;
using System.IO;

namespace Broiler.Graphics.Tests.Shared;

/// <summary>The checkout that a test was built in, for tests that read files of the repository.</summary>
internal static class RepositoryRoot
{
    public const string Solution = "Broiler.Graphics.slnx";

    public static string Find()
    {
        for (DirectoryInfo? folder = new(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, Solution)))
                return folder.FullName;
        }

        throw new DirectoryNotFoundException($"There is no {Solution} above {AppContext.BaseDirectory}.");
    }
}
