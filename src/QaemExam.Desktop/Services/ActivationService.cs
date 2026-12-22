using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace QaemExam.Desktop.Services;

public static class ActivationService
{
    private const string RegistryPath = @"SOFTWARE\QaemSystem\QaemExam";
    // SHA-256 of the initial master key after removing separators.
    // The raw product key is intentionally not stored in the repository.
    private const string InitialKeyHash = "1A98678F27FF92DC2A5FF21002223183D0B1BC0DA27ED7542DBA5EF430758B72";

    public static bool IsActivated()
    {
        try
        {
            var machineId = ReadMachineId();
            if (string.IsNullOrWhiteSpace(machineId))
                return false;

            using var key = Registry.LocalMachine.OpenSubKey(RegistryPath, writable: false);
            var savedMachine = key?.GetValue("MachineBinding") as string;
            var savedProof = key?.GetValue("ActivationProof") as string;
            var installLocation = key?.GetValue("InstallLocation") as string;
            var executablePath = Environment.ProcessPath;

            return IsExpectedInstallPath(installLocation, executablePath) &&
                   FixedEquals(savedMachine, Hash(machineId)) &&
                   FixedEquals(savedProof, Hash(machineId + "|" + InitialKeyHash));
        }
        catch (System.Security.SecurityException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string? ReadMachineId()
    {
        using var key = Registry.LocalMachine.OpenSubKey(
            @"SOFTWARE\Microsoft\Cryptography", writable: false);
        return key?.GetValue("MachineGuid") as string;
    }

    private static bool IsExpectedInstallPath(string? installLocation, string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(installLocation) || string.IsNullOrWhiteSpace(executablePath))
            return false;

        try
        {
            var expected = Path.GetFullPath(installLocation)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var actual = Path.GetFullPath(executablePath);
            return string.Equals(
                Path.GetDirectoryName(actual)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                expected,
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static bool FixedEquals(string? left, string right)
    {
        if (string.IsNullOrWhiteSpace(left))
            return false;

        var leftBytes = Encoding.ASCII.GetBytes(left.ToUpperInvariant());
        var rightBytes = Encoding.ASCII.GetBytes(right.ToUpperInvariant());
        return leftBytes.Length == rightBytes.Length &&
               CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }
}
