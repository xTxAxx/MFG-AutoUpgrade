using System;
using System.IO;

namespace MFG.AutoUpgrade.Core
{
    public class GameRunningException : Exception
    {
        public System.Collections.Generic.List<string> Processes { get; private set; }
        public GameRunningException(System.Collections.Generic.List<string> processes)
            : base("Game is running")
        {
            Processes = processes ?? new System.Collections.Generic.List<string>();
        }
    }

    public class RestoreNeedsPermissionException : Exception
    {
        public string Directory { get; private set; }
        public RestoreNeedsPermissionException(string directory, Exception inner) : base("Access denied", inner)
        {
            Directory = directory;
        }
    }

    public static class ErrorKeys
    {
        public static string For(Exception ex)
        {
            var gh = ex as GitHubException;
            if (gh != null) return gh.Key;
            if (ex is GameRunningException) return "error.gameRunning";
            if (ex is ZipSafetyException) return ((ZipSafetyException)ex).Key;
            if (ex is UnauthorizedAccessException) return "error.permission.denied";
            if (ex is FileNotFoundException) return "error.fileMissing";
            if (ex is DirectoryNotFoundException) return "error.fileMissing";
            if (ex is InvalidDataException) return "error.io";
            if (ex is System.IO.IOException) return "error.io";
            if (ex is OperationCanceledException) return "error.cancelled";
            return "error.unexpected";
        }
    }
}
