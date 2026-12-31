namespace Simulacity.Transport.NamedPipes;

/// <summary>
/// Keeps a pipe name to one publisher (decision 0076), with a file in the temporary folder that is held
/// open and locked. The system lets go of the lock when the process ends, however it ends, so the file
/// left behind doesn't stop the next one.
/// </summary>
/// <remarks>
/// The pipe itself can't do this: on Linux and macOS it's a socket file, which a new server deletes and
/// replaces, and on Windows any process can add another instance of a pipe.
/// </remarks>
internal static class PipeLock
{
    /// <summary>Takes the lock. Disposing of what's returned lets it go.</summary>
    /// <exception cref="IOException">Someone else has it, or the file can't be made or opened.</exception>
    public static FileStream Take(string pipeName)
    {
        string path = PipePath(pipeName) + ".lock";
        try
        {
            // The file is never written, and read access is enough to lock it, so one left by another user
            // of a shared temporary folder can still be locked. Linux may refuse to open such a file with a
            // mode that could create it, so try without first.
            try
            {
                return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            }
            catch (FileNotFoundException)
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.Read, FileShare.None);
            }
        }
        catch (IOException e) when (e.GetType() == typeof(IOException) && File.Exists(path))
        {
            // A plain IOException for a file that is there means it's locked.
            throw new IOException(
                $"Another simulator is already running and has the render pipe '{pipeName}'. Stop it first.", e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw CannotCreate(pipeName, e);
        }
    }

    /// <summary>The error for a pipe that can't be created.</summary>
    public static IOException CannotCreate(string pipeName, Exception cause) =>
        new(
            OperatingSystem.IsWindows()
                ? $"Can't create the render pipe '{pipeName}': {FirstLine(cause)}"
                : $"Can't create the render pipe '{pipeName}' at '{PipePath(pipeName)}' (TMPDIR sets the folder): {FirstLine(cause)}",
            cause);

    // An ArgumentException adds lines that repeat the value it was given.
    private static string FirstLine(Exception e) => e.Message.ReplaceLineEndings("\n").Split('\n')[0];

    // Where .NET puts the socket for a pipe on Linux and macOS. On Windows it only places the lock file.
    private static string PipePath(string pipeName) =>
        Path.IsPathRooted(pipeName) ? pipeName : Path.Combine(Path.GetTempPath(), "CoreFxPipe_" + pipeName);
}
