using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace QaemExam.Desktop.Services;

public static class ActivationService
{
    private const string RegistryPath = @"SOFTWARE\QaemSystem\QaemExam";
    private const string InitialKeyHash = "5EB015653A5FE316FD3307E30ADFC9ECF35A112755B63DB312595658E6FCC599";
    private const string EntropyText = "QaemSystem|QaemExam|machine-license|v1";
    private const uint CryptProtectLocalMachine = 0x00000004;
    private const uint CryptProtectUiForbidden = 0x00000001;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Length;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob input,
        string description,
        ref DataBlob optionalEntropy,
        IntPtr reserved,
        IntPtr prompt,
        uint flags,
        out DataBlob output);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob input,
        out IntPtr description,
        ref DataBlob optionalEntropy,
        IntPtr reserved,
        IntPtr prompt,
        uint flags,
        out DataBlob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    public static bool IsActivated()
    {
        try
        {
            if (!TryReadInstallerRegistration(
                    out var machineId,
                    out var installLocation,
                    out var activationProof))
                return false;

            var executablePath = Environment.ProcessPath;
            if (!IsExpectedInstallPath(installLocation, executablePath))
                return false;

            var expectedPayload = BuildLicensePayload(machineId, installLocation, activationProof);
            var licensePath = GetLicensePath();

            if (File.Exists(licensePath))
            {
                try
                {
                    var protectedBytes = File.ReadAllBytes(licensePath);
                    var actualPayload = UnprotectForThisMachine(protectedBytes);
                    if (CryptographicOperations.FixedTimeEquals(
                            actualPayload,
                            Encoding.UTF8.GetBytes(expectedPayload)))
                        return true;
                }
                catch (Exception exception) when (
                    exception is CryptographicException or Win32Exception or IOException)
                {
                    // A stale token from an older official installation can be re-issued
                    // only after the current HKLM machine registration has passed validation.
                }

                File.Delete(licensePath);
            }

            // The official installer writes the machine-bound registration to HKLM.
            // On first launch, turn that registration into a DPAPI LocalMachine token.
            // A copied token cannot be decrypted on a different Windows installation.
            var directory = Path.GetDirectoryName(licensePath)
                ?? throw new InvalidOperationException("The license directory is unavailable.");
            Directory.CreateDirectory(directory);

            var protectedToken = ProtectForThisMachine(Encoding.UTF8.GetBytes(expectedPayload));
            var temporaryPath = licensePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(
                           temporaryPath,
                           FileMode.CreateNew,
                           FileAccess.Write,
                           FileShare.None,
                           4096,
                           FileOptions.WriteThrough))
                {
                    stream.Write(protectedToken);
                    stream.Flush(flushToDisk: true);
                }

                File.Move(temporaryPath, licensePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }

            return File.Exists(licensePath);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            System.Security.SecurityException or Win32Exception or
            CryptographicException or InvalidOperationException or
            ArgumentException)
        {
            return false;
        }
    }

    private static bool TryReadInstallerRegistration(
        out string machineId,
        out string installLocation,
        out string activationProof)
    {
        machineId = string.Empty;
        installLocation = string.Empty;
        activationProof = string.Empty;

        using var machineKey = Registry.LocalMachine.OpenSubKey(
            @"SOFTWARE\Microsoft\Cryptography", writable: false);
        machineId = machineKey?.GetValue("MachineGuid") as string ?? string.Empty;
        if (string.IsNullOrWhiteSpace(machineId))
            return false;

        using var productKey = Registry.LocalMachine.OpenSubKey(RegistryPath, writable: false);
        installLocation = productKey?.GetValue("InstallLocation") as string ?? string.Empty;
        var savedMachineBinding = productKey?.GetValue("MachineBinding") as string;
        activationProof = productKey?.GetValue("ActivationProof") as string ?? string.Empty;

        return !string.IsNullOrWhiteSpace(installLocation) &&
               FixedEquals(savedMachineBinding, Hash(machineId)) &&
               FixedEquals(activationProof, Hash(machineId + "|" + InitialKeyHash));
    }

    private static string BuildLicensePayload(
        string machineId,
        string installLocation,
        string activationProof)
    {
        var normalizedPath = Path.GetFullPath(installLocation)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Join(
            Environment.NewLine,
            "QaemExam",
            "MachineLicense:v1",
            machineId,
            normalizedPath,
            activationProof);
    }

    private static string GetLicensePath()
    {
        var commonData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (string.IsNullOrWhiteSpace(commonData))
            throw new InvalidOperationException("Windows CommonApplicationData is unavailable.");

        return Path.Combine(commonData, "QaemSystem", "QaemExam", "license.dat");
    }

    private static bool IsExpectedInstallPath(string? installLocation, string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(installLocation) || string.IsNullOrWhiteSpace(executablePath))
            return false;

        try
        {
            var expected = Path.GetFullPath(installLocation)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var actualDirectory = Path.GetDirectoryName(Path.GetFullPath(executablePath))
                ?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            return string.Equals(expected, actualDirectory, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (
            exception is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    private static byte[] ProtectForThisMachine(byte[] plaintext)
    {
        var input = CreateBlob(plaintext);
        var entropy = CreateBlob(Encoding.UTF8.GetBytes(EntropyText));
        try
        {
            if (!CryptProtectData(
                    ref input,
                    "QaemExam machine-bound license",
                    ref entropy,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectLocalMachine | CryptProtectUiForbidden,
                    out var output))
                throw new Win32Exception(Marshal.GetLastWin32Error());

            try
            {
                var result = new byte[output.Length];
                Marshal.Copy(output.Data, result, 0, output.Length);
                return result;
            }
            finally
            {
                if (output.Data != IntPtr.Zero)
                    LocalFree(output.Data);
            }
        }
        finally
        {
            FreeBlob(input);
            FreeBlob(entropy);
        }
    }

    private static byte[] UnprotectForThisMachine(byte[] ciphertext)
    {
        var input = CreateBlob(ciphertext);
        var entropy = CreateBlob(Encoding.UTF8.GetBytes(EntropyText));
        IntPtr description = IntPtr.Zero;
        try
        {
            if (!CryptUnprotectData(
                    ref input,
                    out description,
                    ref entropy,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectUiForbidden,
                    out var output))
                throw new Win32Exception(Marshal.GetLastWin32Error());

            try
            {
                var result = new byte[output.Length];
                Marshal.Copy(output.Data, result, 0, output.Length);
                return result;
            }
            finally
            {
                if (output.Data != IntPtr.Zero)
                    LocalFree(output.Data);
            }
        }
        finally
        {
            if (description != IntPtr.Zero)
                LocalFree(description);
            FreeBlob(input);
            FreeBlob(entropy);
        }
    }

    private static DataBlob CreateBlob(byte[] bytes)
    {
        var pointer = Marshal.AllocHGlobal(Math.Max(1, bytes.Length));
        if (bytes.Length > 0)
            Marshal.Copy(bytes, 0, pointer, bytes.Length);
        return new DataBlob { Length = bytes.Length, Data = pointer };
    }

    private static void FreeBlob(DataBlob blob)
    {
        if (blob.Data != IntPtr.Zero)
            Marshal.FreeHGlobal(blob.Data);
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
