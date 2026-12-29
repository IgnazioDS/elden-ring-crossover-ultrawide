using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;

internal static class EldenRingUltrawideLauncher
{
    private const string GameDirectory = @"C:\Program Files (x86)\Steam\steamapps\common\ELDEN RING\Game";
    private const string OriginalPath = GameDirectory + @"\eldenring.exe";
    private const string TemporaryPath = GameDirectory + @"\eldenring_ultrawide_tmp.exe";
    private const string StagingPath = GameDirectory + @"\.eldenring_ultrawide_tmp.exe.new";
    private const string LogPath = @"C:\EldenRingTools\elden-ring-ultrawide.log";

    private const string Sha1171 = "1a3547101327f65d0c76da2f9190ac0aa66871ea42bae2aecc61e11a8b597891";
    private const string Sha1172 = "f9118fea2cfd8fa3901e8060bfadb1552cb2471771ded8a5b662c4e298ffb328";

    private const long PatchOffset1171 = 0x19ED05E;
    private const long PatchOffset1172 = 0x19EE74E;

    private static readonly byte[] ExpectedSignature1171 = { 0x74, 0x4F, 0x45, 0x8B, 0x94, 0xCC };
    private static readonly byte[] ExpectedSignature1172 = { 0x74, 0x4F, 0x45, 0x8B, 0x94, 0xCC };

    private sealed class PatchProfile
    {
        internal string Name;
        internal string Sha256;
        internal long PatchOffset;
        internal byte[] Signature;
    }

    private static void Log(string message)
    {
        File.AppendAllText(LogPath, DateTime.Now.ToString("s") + " " + message + Environment.NewLine);
    }

    private static void DeleteTemporaryFiles()
    {
        try { if (File.Exists(StagingPath)) File.Delete(StagingPath); } catch { }
        try { if (File.Exists(TemporaryPath)) File.Delete(TemporaryPath); } catch { }
    }

    private static string ToLowerHex(byte[] bytes)
    {
        return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
    }

    private static PatchProfile FindProfile()
    {
        using (var sha = SHA256.Create())
        using (var stream = File.OpenRead(OriginalPath))
        {
            string actualHash = ToLowerHex(sha.ComputeHash(stream));

            if (actualHash == Sha1171)
                return new PatchProfile { Name = "1.17.1", Sha256 = Sha1171, PatchOffset = PatchOffset1171, Signature = ExpectedSignature1171 };

            if (actualHash == Sha1172)
                return new PatchProfile { Name = "1.17.2", Sha256 = Sha1172, PatchOffset = PatchOffset1172, Signature = ExpectedSignature1172 };

            throw new InvalidDataException("unsupported Elden Ring executable SHA-256: " + actualHash);
        }
    }

    [STAThread]
    private static int Main()
    {
        bool ownsMutex;
        using (var mutex = new Mutex(true, @"Local\EldenRingUltrawideLauncher", out ownsMutex))
        {
            if (!ownsMutex)
            {
                Log("launch ignored: another launcher is already active");
                return 0;
            }

            Log("cold launch started");
            try
            {
                DeleteTemporaryFiles();

                PatchProfile profile = FindProfile();
                Log("detected Elden Ring " + profile.Name);

                using (var source = new FileStream(OriginalPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (source.Length <= profile.PatchOffset + profile.Signature.Length)
                        throw new InvalidDataException("clean executable is smaller than the expected patch offset");

                    source.Position = profile.PatchOffset;
                    for (int index = 0; index < profile.Signature.Length; index++)
                    {
                        int value = source.ReadByte();
                        if (value != profile.Signature[index])
                            throw new InvalidDataException("ultrawide signature mismatch; clean executable was not modified");
                    }
                }

                File.Copy(OriginalPath, StagingPath, true);
                using (var staging = new FileStream(StagingPath, FileMode.Open, FileAccess.Write, FileShare.None))
                {
                    staging.Position = profile.PatchOffset;
                    staging.WriteByte(0xEB);
                    staging.Flush(true);
                }
                File.Move(StagingPath, TemporaryPath);
                Log("temporary executable ready: profile=" + profile.Name + " offset=" + profile.PatchOffset.ToString("X"));

                var startInfo = new ProcessStartInfo
                {
                    FileName = TemporaryPath,
                    WorkingDirectory = GameDirectory,
                    UseShellExecute = false
                };
                using (var game = Process.Start(startInfo))
                {
                    if (game == null)
                        throw new InvalidOperationException("Windows did not return an Elden Ring process");
                    game.WaitForExit();
                    Log("game process finished: launcher_exit=" + game.ExitCode);
                }
                return 0;
            }
            catch (Exception error)
            {
                Log("ERROR: " + error.GetType().Name + ": " + error.Message);
                return 1;
            }
            finally
            {
                DeleteTemporaryFiles();
                Log("temporary executable cleaned");
                mutex.ReleaseMutex();
            }
        }
    }
}

