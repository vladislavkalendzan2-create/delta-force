using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;

namespace DFOverlay
{
    internal static class UpdateInstaller
    {
        const string ProductName = "DF-Tactical-Overlay";
        const string StagePrefix = ".df-update-";
        const string HelperName = "DF-Update-Helper.exe";
        const string ReplacementName = "replacement.exe";
        const string BackupName = "previous.exe";
        const string ReadyName = "ready.signal";
        const string ApplySwitch = "--apply-update";
        const string FinishSwitch = "--finish-update";

        public static string CreateStagingDirectory()
        {
            string target = CurrentExecutable();
            RequireProductFilename(Path.GetFileName(target));
            RequireRegularFile(target);
            string installDirectory = Path.GetDirectoryName(target);
            RequireDirectory(installDirectory);
            string stage = Path.Combine(installDirectory, StagePrefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            return ValidateStage(stage, installDirectory);
        }

        public static void Launch(string stagingDirectory, string executableSha256, Version version)
        {
            string target = CurrentExecutable();
            string targetName = Path.GetFileName(target);
            RequireProductFilename(targetName);
            string stage = ValidateStage(stagingDirectory, Path.GetDirectoryName(target));
            string replacement = Path.Combine(stage, ReplacementName);
            string expected = ValidateDigest(executableSha256);
            ValidateReplacement(replacement, expected, version, Assembly.GetExecutingAssembly().GetName().Version);

            string helper = Path.Combine(stage, HelperName);
            File.Copy(target, helper, false);
            using (Process parent = Process.GetCurrentProcess())
            {
                string arguments = String.Join(" ", ApplySwitch, Quote(targetName), parent.Id.ToString(CultureInfo.InvariantCulture),
                    ProcessStart(parent), expected, version.ToString(3));
                using (Process process = StartExecutable(helper, arguments, Path.GetDirectoryName(target)))
                {
                    if (process == null) throw new IOException("Не удалось запустить установку обновления.");
                }
            }
        }

        public static int Apply(string[] args)
        {
            string helper = CurrentExecutable();
            string stage = Path.GetDirectoryName(helper);
            string installDirectory = Path.GetDirectoryName(stage);
            string target = null;
            string backup = null;
            string originalDigest = null;
            string replacementDigest = null;
            bool parentExited = false;
            bool competingInstance = false;
            bool stagedUpdate = false;
            bool startupProcessMayBeRunning = false;
            try
            {
                if (args == null || args.Length != 6 || args[0] != ApplySwitch ||
                    !String.Equals(Path.GetFileName(helper), HelperName, StringComparison.OrdinalIgnoreCase))
                    return 1;
                stage = ValidateStage(stage, installDirectory);
                RequireProductFilename(args[1]);
                target = Path.Combine(installDirectory, args[1]);
                backup = Path.Combine(stage, BackupName);
                int parentId;
                long parentStart;
                Version version;
                if (!TryReadIdentity(args[2], args[3], out parentId, out parentStart) ||
                    !Version.TryParse(args[5], out version) || version.Build < 0)
                    return 1;
                replacementDigest = ValidateDigest(args[4]);
                originalDigest = HashFile(helper);
                string replacement = Path.Combine(stage, ReplacementName);
                ValidateReplacement(replacement, replacementDigest, version, Assembly.GetExecutingAssembly().GetName().Version);

                Exception failure = null;
                string failureMessage = null;
                using (var gate = new Mutex(false, LockName(target)))
                {
                    bool lockTaken = false;
                    try
                    {
                        try { lockTaken = gate.WaitOne(1000); }
                        catch (AbandonedMutexException) { lockTaken = true; }
                        if (!lockTaken) throw new IOException("Для этого приложения уже выполняется обновление.");

                        using (Process parent = FindProcess(parentId, parentStart, target))
                        {
                            if (parent != null && !parent.WaitForExit(30000))
                                throw new TimeoutException("Приложение не успело закрыться.");
                        }
                        parentExited = true;
                        RequireRegularFile(target);
                        if (!DigestEquals(HashFile(target), originalDigest))
                        {
                            competingInstance = true;
                            throw new IOException("Файл приложения изменился, пока загружалось обновление.");
                        }
                        competingInstance = HasRunningInstance(target);
                        if (competingInstance) throw new IOException("Закройте остальные окна приложения.");
                        if (File.Exists(backup) || File.Exists(Path.Combine(stage, ReadyName)))
                            throw new IOException("Папка установки уже использовалась.");

                        // File.Replace keeps the previous image on the same volume until the new process starts.
                        stagedUpdate = true;
                        File.Replace(replacement, target, backup, true);
                        using (Process updated = StartExecutable(target, FinishArguments(stage), installDirectory))
                        {
                            if (updated == null) throw new IOException("Не удалось запустить новую версию.");
                            try
                            {
                                if (!WaitForStartup(updated, stage, ref startupProcessMayBeRunning))
                                    throw new IOException("Не удалось запустить новую версию.");
                            }
                            finally
                            {
                                if (startupProcessMayBeRunning && updated.HasExited)
                                    startupProcessMayBeRunning = false;
                            }
                        }
                        return 0;
                    }
                    catch (Exception error)
                    {
                        failure = error;
                        failureMessage = Recover(target, stage, backup, originalDigest, replacementDigest, parentExited,
                            competingInstance, stagedUpdate, startupProcessMayBeRunning);
                    }
                    finally
                    {
                        if (lockTaken) gate.ReleaseMutex();
                    }
                }
                ShowFailure(failureMessage, failure);
                return 1;
            }
            catch (Exception error)
            {
                ShowFailure("Не удалось подготовить обновление.", error);
                return 1;
            }
        }

        public static void NotifyStarted(string[] args)
        {
            if (args == null || args.Length != 4 || args[0] != FinishSwitch || !IsStageName(args[1])) return;
            int helperId;
            long helperStart;
            if (!TryReadIdentity(args[2], args[3], out helperId, out helperStart)) return;
            string installDirectory = Path.GetDirectoryName(CurrentExecutable());
            string stage;
            try
            {
                stage = ValidateStage(Path.Combine(installDirectory, args[1]), installDirectory);
                string helperPath = Path.Combine(stage, HelperName);
                using (Process helper = FindProcess(helperId, helperStart, helperPath))
                {
                    if (helper == null)
                    {
                        // When rollback completes quickly, the restored program can start after the helper exits.
                        // Only clean this case when the reserve is gone and the helper is a copy of the restored EXE.
                        if (File.Exists(Path.Combine(stage, BackupName))) return;
                        RequireRegularFile(helperPath);
                        if (!DigestEquals(HashFile(helperPath), HashFile(CurrentExecutable()))) return;
                    }
                }
                string signal = Path.Combine(stage, ReadyName);
                using (Process self = Process.GetCurrentProcess())
                using (var marker = new FileStream(signal, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                using (var writer = new StreamWriter(marker, new UTF8Encoding(false)))
                    writer.Write(ProcessIdentity(self));
            }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }
            catch (ArgumentException) { return; }
            catch (InvalidOperationException) { return; }
            catch (Win32Exception) { return; }

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    using (Process helper = FindProcess(helperId, helperStart, Path.Combine(stage, HelperName)))
                    {
                        if (helper != null && !helper.WaitForExit(180000)) return;
                    }
                    ClearStagingDirectory(stage);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (InvalidOperationException) { }
                catch (Win32Exception) { }
            });
        }

        public static void ClearStagingDirectory(string path)
        {
            string stage;
            try { stage = ValidateStage(path, Path.GetDirectoryName(CurrentExecutable())); }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }
            catch (ArgumentException) { return; }
            DeleteKnownFile(stage, ReplacementName);
            DeleteKnownFile(stage, BackupName);
            DeleteKnownFile(stage, ReadyName);
            DeleteKnownFile(stage, HelperName);
            try { Directory.Delete(stage, false); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static string Recover(string target, string stage, string backup, string originalDigest, string replacementDigest,
            bool parentExited, bool competingInstance, bool stagedUpdate, bool startupProcessMayBeRunning)
        {
            string message = "Обновление не установлено.";
            if (startupProcessMayBeRunning)
                return "Не удалось подтвердить запуск новой версии. Предыдущая версия сохранена в папке " + stage + ".";
            try
            {
                if (stagedUpdate && File.Exists(backup))
                {
                    RequireRegularFile(backup);
                    if (!DigestEquals(HashFile(backup), originalDigest))
                        throw new IOException("Не удалось проверить резервную копию.");
                    if (File.Exists(target))
                    {
                        RequireRegularFile(target);
                        if (!DigestEquals(HashFile(target), replacementDigest))
                            throw new IOException("Файл приложения был изменён. Резервная копия сохранена.");
                        File.Replace(backup, target, null, true);
                    }
                    else File.Move(backup, target);
                    message = "Обновление не установлено. Предыдущая версия восстановлена.";
                }
                if (parentExited && !competingInstance)
                {
                    RequireRegularFile(target);
                    if (DigestEquals(HashFile(target), originalDigest) && !HasRunningInstance(target))
                    {
                        DeleteKnownFile(stage, ReadyName);
                        using (Process original = StartExecutable(target, FinishArguments(stage), Path.GetDirectoryName(target)))
                        {
                            if (original == null) message += " Откройте приложение вручную.";
                        }
                    }
                }
            }
            catch (Exception recoveryError)
            {
                message += File.Exists(backup) ? " Резервная копия сохранена в файле " + backup + "." : " Откройте приложение вручную.";
                return message + "\n" + recoveryError.Message;
            }
            DeleteKnownFile(stage, ReplacementName);
            return message;
        }

        static bool WaitForStartup(Process process, string stage, ref bool mayBeRunning)
        {
            mayBeRunning = true;
            if (process.WaitForExit(0))
            {
                mayBeRunning = false;
                return false;
            }
            int launchedId = process.Id;
            long launchedTime = process.StartTime.ToUniversalTime().Ticks;
            IntPtr launchedHandle = process.Handle;
            string expected = launchedId.ToString(CultureInfo.InvariantCulture) + " " + launchedTime.ToString(CultureInfo.InvariantCulture);
            string marker = Path.Combine(stage, ReadyName);
            Stopwatch timer = Stopwatch.StartNew();
            while (timer.ElapsedMilliseconds < 30000)
            {
                if (HasStartupSignal(marker, expected)) return true;
                if (process.WaitForExit(200))
                {
                    mayBeRunning = false;
                    return HasStartupSignal(marker, expected);
                }
            }
            if (HasStartupSignal(marker, expected)) return true;
            if (!process.HasExited && process.Handle == launchedHandle && process.Id == launchedId &&
                process.StartTime.ToUniversalTime().Ticks == launchedTime)
                process.Kill();
            mayBeRunning = !process.WaitForExit(5000);
            if (mayBeRunning) throw new TimeoutException("Новая версия не подтвердила запуск и не закрылась.");
            return false;
        }

        static bool HasStartupSignal(string path, string expected)
        {
            try
            {
                RequireRegularFile(path);
                if (new FileInfo(path).Length > 100) return false;
                return String.Equals(File.ReadAllText(path), expected, StringComparison.Ordinal);
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        static Process StartExecutable(string path, string arguments, string workingDirectory)
        {
            return Process.Start(new ProcessStartInfo(path, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = workingDirectory
            });
        }

        static string FinishArguments(string stage)
        {
            using (Process process = Process.GetCurrentProcess())
                return String.Join(" ", FinishSwitch, Quote(Path.GetFileName(stage)), ProcessIdentity(process));
        }

        static bool HasRunningInstance(string target)
        {
            bool running = false;
            foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(target)))
            {
                using (process)
                {
                    try
                    {
                        if (!process.HasExited && String.Equals(process.MainModule.FileName, target, StringComparison.OrdinalIgnoreCase))
                            running = true;
                    }
                    catch (InvalidOperationException) { }
                    catch (Win32Exception) { }
                }
            }
            return running;
        }

        static Process FindProcess(int id, long started, string expectedPath)
        {
            Process process;
            try { process = Process.GetProcessById(id); }
            catch (ArgumentException) { return null; }
            try
            {
                if (!process.HasExited && process.StartTime.ToUniversalTime().Ticks == started)
                {
                    if (!String.Equals(process.MainModule.FileName, expectedPath, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Путь запущенного приложения изменился.");
                    return process;
                }
            }
            catch (InvalidOperationException) { }
            catch
            {
                process.Dispose();
                throw;
            }
            process.Dispose();
            return null;
        }

        static bool TryReadIdentity(string idText, string timeText, out int id, out long time)
        {
            time = 0;
            return Int32.TryParse(idText, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0 &&
                Int64.TryParse(timeText, NumberStyles.None, CultureInfo.InvariantCulture, out time) && time > 0;
        }

        static string ProcessIdentity(Process process)
        {
            return process.Id.ToString(CultureInfo.InvariantCulture) + " " + ProcessStart(process);
        }

        static string ProcessStart(Process process)
        {
            return process.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture);
        }

        static void ValidateReplacement(string path, string digest, Version announced, Version installed)
        {
            RequireRegularFile(path);
            if (announced == null || announced.Build < 0 || ProjectVersion(announced).CompareTo(ProjectVersion(installed)) <= 0)
                throw new IOException("Версия обновления должна быть новее установленной.");
            if (!DigestEquals(HashFile(path), digest))
                throw new IOException("Контрольная сумма новой программы не совпадает.");
            AssemblyName assembly;
            try { assembly = AssemblyName.GetAssemblyName(path); }
            catch (BadImageFormatException) { throw new IOException("Загруженный файл не является программой .NET."); }
            if (!IsProductFilename(assembly.Name + ".exe") || ProjectVersion(assembly.Version) != ProjectVersion(announced))
                throw new IOException("Загруженная программа не соответствует объявленной версии.");
            RequireExecutableImage(path);
        }

        static Version ProjectVersion(Version version)
        {
            return new Version(version.Major, version.Minor, Math.Max(0, version.Build));
        }

        static void RequireExecutableImage(string path)
        {
            using (var image = new BinaryReader(File.OpenRead(path)))
            {
                if (image.BaseStream.Length < 64 || image.ReadUInt16() != 0x5A4D)
                    throw new IOException("Загруженный файл не является программой Windows.");
                image.BaseStream.Position = 60;
                uint header = image.ReadUInt32();
                if (header < 64 || (long)header + 24 > image.BaseStream.Length)
                    throw new IOException("Повреждён заголовок новой программы.");
                image.BaseStream.Position = header;
                if (image.ReadUInt32() != 0x4550)
                    throw new IOException("Повреждён заголовок новой программы.");
                image.BaseStream.Position = (long)header + 22;
                ushort flags = image.ReadUInt16();
                if ((flags & 0x0002) == 0 || (flags & 0x2000) != 0)
                    throw new IOException("Загруженный файл не является исполняемой программой.");
            }
        }

        static string LockName(string path)
        {
            using (var sha = SHA256.Create())
                return "Local\\DFOverlay.Update." + ToHex(sha.ComputeHash(Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
        }

        static string HashFile(string path)
        {
            using (var sha = SHA256.Create())
            using (var data = File.OpenRead(path))
                return ToHex(sha.ComputeHash(data));
        }

        static string ToHex(byte[] bytes)
        {
            return BitConverter.ToString(bytes).Replace("-", "");
        }

        static string ValidateDigest(string value)
        {
            if (value == null || value.Length != 64) throw new ArgumentException("Не указана контрольная сумма обновления.");
            foreach (char digit in value)
                if (!Uri.IsHexDigit(digit)) throw new ArgumentException("Неверная контрольная сумма обновления.");
            return value;
        }

        static bool DigestEquals(string a, string b)
        {
            return String.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        static string ValidateStage(string path, string installDirectory)
        {
            string fullPath = Path.GetFullPath(path);
            if (!String.Equals(Path.GetDirectoryName(fullPath), installDirectory, StringComparison.OrdinalIgnoreCase) ||
                !IsStageName(Path.GetFileName(fullPath)))
                throw new IOException("Неверная папка установки обновления.");
            RequireDirectory(installDirectory);
            RequireDirectory(fullPath);
            return fullPath;
        }

        static bool IsStageName(string name)
        {
            Guid id;
            return name != null && name.Length == StagePrefix.Length + 32 && name.StartsWith(StagePrefix, StringComparison.OrdinalIgnoreCase) &&
                Guid.TryParseExact(name.Substring(StagePrefix.Length), "N", out id);
        }

        static string CurrentExecutable()
        {
            return Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
        }

        static void RequireProductFilename(string filename)
        {
            if (!IsProductFilename(filename))
                throw new IOException("Для установки требуется стандартное имя файла DELTA FORCE Tactical Overlay.");
        }

        static bool IsProductFilename(string filename)
        {
            if (String.Equals(filename, ProductName + ".exe", StringComparison.OrdinalIgnoreCase)) return true;
            string prefix = ProductName + "-";
            Version version;
            return filename.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && filename.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                Version.TryParse(filename.Substring(prefix.Length, filename.Length - prefix.Length - 4), out version) && version.Build >= 0;
        }

        static void RequireRegularFile(string path)
        {
            if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                throw new IOException("Ссылка или папка вместо файла обновления.");
        }

        static void RequireDirectory(string path)
        {
            if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                throw new IOException("Обновление нельзя установить через ссылку на папку.");
        }

        static void DeleteKnownFile(string stage, string name)
        {
            string file = Path.Combine(stage, name);
            try
            {
                RequireRegularFile(file);
                File.Delete(file);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static void ShowFailure(string message, Exception error)
        {
            MessageBox.Show(message + "\n\n" + error.Message, "DELTA FORCE — обновление приложения",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        static string Quote(string value)
        {
            return "\"" + value + "\"";
        }
    }
}
