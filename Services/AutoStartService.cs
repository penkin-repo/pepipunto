using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace Pepipunto.Services
{
    /// <summary>
    /// Управление автозапуском с правами администратора (HighestAvailable) через Планировщик задач Windows (schtasks.exe).
    /// Обычная ветка реестра HKCU\...\Run блокирует программы с requireAdministrator при входе в Windows,
    /// поэтому используется задача Планировщика с RunLevel=HighestAvailable и флагом --minimized (в трей).
    /// </summary>
    public sealed class AutoStartService
    {
        private const string TaskName = "PepipuntoAutoStart";

        public static bool IsRunningAsAdministrator()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        public bool IsEnabled()
        {
            int exitCode = RunSchtasks("/Query /TN \"" + TaskName + "\"");
            return exitCode == 0;
        }

        public bool Enable(out string errorMessage)
        {
            errorMessage = null;
            if (!IsRunningAsAdministrator())
            {
                errorMessage = "Для настройки автозапуска от администратора запустите Pepipunto с правами администратора.";
                return false;
            }

            string exePath = Assembly.GetExecutingAssembly().Location;
            string workingDir = Path.GetDirectoryName(exePath) ?? string.Empty;
            string currentUser = WindowsIdentity.GetCurrent().Name;

            string xmlContent = BuildTaskXml(currentUser, exePath, "--minimized", workingDir);
            string tempXml = Path.Combine(Path.GetTempPath(), "PepipuntoTask_" + Guid.NewGuid().ToString("N") + ".xml");

            try
            {
                File.WriteAllText(tempXml, xmlContent, Encoding.Unicode);
                string output;
                int code = RunSchtasksWithOutput("/Create /F /TN \"" + TaskName + "\" /XML \"" + tempXml + "\"", out output);
                if (code != 0)
                {
                    errorMessage = string.IsNullOrWhiteSpace(output)
                        ? "schtasks вернул код ошибки " + code
                        : output.Trim();
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
            finally
            {
                try
                {
                    if (File.Exists(tempXml))
                        File.Delete(tempXml);
                }
                catch
                {
                    // Игнорируем ошибку удаления временного файла
                }
            }
        }

        public bool Disable(out string errorMessage)
        {
            errorMessage = null;
            if (!IsEnabled())
                return true;

            string output;
            int code = RunSchtasksWithOutput("/Delete /F /TN \"" + TaskName + "\"", out output);
            if (code != 0)
            {
                errorMessage = string.IsNullOrWhiteSpace(output)
                    ? "schtasks вернул код ошибки " + code
                    : output.Trim();
                return false;
            }

            return true;
        }

        private static string BuildTaskXml(string userId, string exePath, string arguments, string workingDir)
        {
            string escapedUser = SecurityElement.Escape(userId);
            string escapedExe = SecurityElement.Escape(exePath);
            string escapedArgs = SecurityElement.Escape(arguments);
            string escapedDir = SecurityElement.Escape(workingDir);

            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                   "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
                   "  <RegistrationInfo>\r\n" +
                   "    <Description>Автозапуск Pepipunto в трей с правами администратора</Description>\r\n" +
                   "  </RegistrationInfo>\r\n" +
                   "  <Triggers>\r\n" +
                   "    <LogonTrigger>\r\n" +
                   "      <Enabled>true</Enabled>\r\n" +
                   "      <UserId>" + escapedUser + "</UserId>\r\n" +
                   "    </LogonTrigger>\r\n" +
                   "  </Triggers>\r\n" +
                   "  <Principals>\r\n" +
                   "    <Principal id=\"Author\">\r\n" +
                   "      <UserId>" + escapedUser + "</UserId>\r\n" +
                   "      <LogonType>InteractiveToken</LogonType>\r\n" +
                   "      <RunLevel>HighestAvailable</RunLevel>\r\n" +
                   "    </Principal>\r\n" +
                   "  </Principals>\r\n" +
                   "  <Settings>\r\n" +
                   "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
                   "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
                   "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
                   "    <AllowHardTerminate>true</AllowHardTerminate>\r\n" +
                   "    <StartWhenAvailable>true</StartWhenAvailable>\r\n" +
                   "    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\r\n" +
                   "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n" +
                   "    <Priority>5</Priority>\r\n" +
                   "    <Enabled>true</Enabled>\r\n" +
                   "  </Settings>\r\n" +
                   "  <Actions Context=\"Author\">\r\n" +
                   "    <Exec>\r\n" +
                   "      <Command>" + escapedExe + "</Command>\r\n" +
                   "      <Arguments>" + escapedArgs + "</Arguments>\r\n" +
                   "      <WorkingDirectory>" + escapedDir + "</WorkingDirectory>\r\n" +
                   "    </Exec>\r\n" +
                   "  </Actions>\r\n" +
                   "</Task>\r\n";
        }

        private static int RunSchtasks(string arguments)
        {
            string unused;
            return RunSchtasksWithOutput(arguments, out unused);
        }

        private static int RunSchtasksWithOutput(string arguments, out string combinedOutput)
        {
            combinedOutput = string.Empty;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                using (Process process = Process.Start(psi))
                {
                    if (process == null)
                        return -1;

                    string stdout = process.StandardOutput.ReadToEnd();
                    string stderr = process.StandardError.ReadToEnd();
                    process.WaitForExit(10000);
                    combinedOutput = (stdout + Environment.NewLine + stderr).Trim();
                    return process.ExitCode;
                }
            }
            catch (Exception ex)
            {
                combinedOutput = ex.Message;
                return -1;
            }
        }
    }
}
