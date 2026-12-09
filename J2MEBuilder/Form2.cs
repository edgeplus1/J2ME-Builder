using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace J2MEBuilder
{
    public partial class Form2 : Form
    {
        private readonly string resPath = Path.Combine(Application.StartupPath, "res");
        private string projectPath = "";
        private string iconPath = "";
        private string manualJdkPath = ""; // Для ручного указания пути к JDK

        public Form2()
        {
            InitializeComponent();
            InitializeReleaseTypeComboBox();
        }

        private void InitializeReleaseTypeComboBox()
        {
            if (comboBox1.Items.Count == 0)
            {
                comboBox1.Items.Add("Beta");
                comboBox1.Items.Add("Release");
                comboBox1.Items.Add("Alpha");
                comboBox1.Items.Add("Pre-Release");
                comboBox1.Items.Add("Release Candidate");
                comboBox1.Items.Add("Debug");
                comboBox1.Items.Add("Stable");
                comboBox1.SelectedIndex = 0;
            }
        }

        #region UI Events
        private void button1_Click(object sender, EventArgs e)
        {
            using (var fbd = new FolderBrowserDialog())
            {
                fbd.Description = "Выберите корневую папку проекта (должна содержать src)";
                if (fbd.ShowDialog() == DialogResult.OK)
                {
                    projectPath = fbd.SelectedPath;
                    textBox1.Text = projectPath;
                    TryDetectAppInfo();
                }
            }
        }

        private void button2_Click(object sender, EventArgs e)
        {
            using (var ofd = new OpenFileDialog())
            {
                ofd.Filter = "PNG Images|*.png|All Files|*.*";
                ofd.Title = "Выберите иконку приложения";
                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    iconPath = ofd.FileName;
                    textBox3.Text = iconPath;
                    try
                    {
                        pictureBox1.Image?.Dispose();
                        pictureBox1.Image = Image.FromFile(iconPath);
                    }
                    catch
                    {
                        Log("Ошибка загрузки превью иконки.");
                    }
                }
            }
        }

        private void buttonBrowseJdk_Click(object sender, EventArgs e)
        {
            using (var fbd = new FolderBrowserDialog())
            {
                fbd.Description = "Выберите корневую папку JDK 8 (должна содержать папку 'bin' с 'javac.exe')";
                if (fbd.ShowDialog() == DialogResult.OK)
                {
                    manualJdkPath = fbd.SelectedPath;
                    textBoxJdkPath.Text = manualJdkPath;
                }
            }
        }

        private async void button3_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(projectPath))
            {
                MessageBox.Show("Сначала выберите папку проекта!", "Внимание", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (string.IsNullOrWhiteSpace(textBox2.Text)) textBox2.Text = "1.0.0";
            if (string.IsNullOrWhiteSpace(textBox4.Text)) textBox4.Text = "MyStudio";
            if (comboBox1.SelectedItem == null) comboBox1.SelectedIndex = 0;

            string version = textBox2.Text.Trim();
            string vendor = textBox4.Text.Trim();
            string releaseType = comboBox1.SelectedItem.ToString();

            if (textBoxJdkPath != null && !string.IsNullOrWhiteSpace(textBoxJdkPath.Text))
            {
                manualJdkPath = textBoxJdkPath.Text.Trim();
            }

            button3.Enabled = false;
            SetProgress(0);

            if (richTextBox1.InvokeRequired)
                richTextBox1.Invoke(new Action(() => richTextBox1.Clear()));
            else
                richTextBox1.Clear();

            Log("Запуск сборщика J2ME...");

            try
            {
                await Task.Run(() => BuildProcess(version, vendor, releaseType));
            }
            finally
            {
                button3.Enabled = true;
            }
        }
        #endregion

        #region Build Logic
        private void BuildProcess(string version, string vendor, string releaseType)
        {
            try
            {
                SetProgress(5);
                Log("[1/6] Поиск JDK 8...");

                string jdkPath = FindJDK8();
                if (string.IsNullOrEmpty(jdkPath))
                    throw new Exception("JDK 8 не найден!\n\n1. Убедитесь, что JDK 8 установлен.\n2. Укажите путь к нему вручную в поле 'JDK Path'.\n3. Проверьте переменную окружения JAVA_HOME.");

                string javacPath = Path.Combine(jdkPath, "bin", "javac.exe");
                string jarPath = Path.Combine(jdkPath, "bin", "jar.exe");
                SetProgress(15);
                Log($"    Найден: {jdkPath}");

                SetProgress(25);
                Log("[2/6] Подготовка директорий...");
                string srcPath = Path.Combine(projectPath, "src");
                if (!Directory.Exists(srcPath)) throw new Exception("Папка 'src' не найдена внутри проекта.");

                if (string.IsNullOrEmpty(version)) version = "1.0.0";

                string buildPath = Path.Combine(projectPath, "build", releaseType, $"v{version}".Replace(" ", "_"));
                string classesPath = Path.Combine(buildPath, "classes");
                string verifiedPath = Path.Combine(buildPath, "verified");

                DeleteDirectorySafe(buildPath);
                Directory.CreateDirectory(classesPath);
                Directory.CreateDirectory(verifiedPath);
                SetProgress(35);
                Log($"    Создано: build\\{releaseType}\\v{version}\\");

                SetProgress(45);
                Log("[2.5/6] Анализ библиотек в папке lib...");
                List<string> userLibs = GetLibraries();
                string userClasspathArg = "";

                if (userLibs.Count > 0)
                {
                    userClasspathArg = $"-classpath {string.Join(";", userLibs.Select(l => $"\"{l}\""))}";
                    Log($"    Найдено библиотек: {userLibs.Count}");
                    foreach (var lib in userLibs)
                    {
                        Log($"       - {Path.GetFileName(lib)}");
                    }
                }
                else
                {
                    Log("    Библиотеки не найдены в папке lib/");
                }

                string midpPath = Path.Combine(resPath, "midpapi20.jar");
                string cldcPath = Path.Combine(resPath, "cldcapi11.jar");
                if (!File.Exists(cldcPath)) throw new Exception("Не найден res\\cldcapi11.jar");
                if (!File.Exists(midpPath)) throw new Exception("Не найден res\\midpapi20.jar");
                string bootClassPath = $"\"{cldcPath}\";\"{midpPath}\"";

                SetProgress(55);
                Log("[3/6] Компиляция Java файлов...");

                string[] javaFiles = Directory.GetFiles(srcPath, "*.java", SearchOption.AllDirectories);
                if (javaFiles.Length == 0) throw new Exception("Файлы .java не найдены в папке src/");
                foreach (var f in javaFiles) Log($"    {Path.GetFileName(f)}");

                string fullMainClass = FindMainMidletClass(javaFiles);
                Log($"    Главный MIDlet: {fullMainClass}");

                string sourcesList = Path.Combine(buildPath, "sources.txt");
                File.WriteAllLines(
                    sourcesList,
                    javaFiles.Select(f => "\"" + f.Replace('\\', '/') + "\"").ToArray(),
                    new UTF8Encoding(false));

                string debugFlag = releaseType == "Debug" ? "-g" : "-g:none";
                string args =
                    $"-bootclasspath {bootClassPath} {userClasspathArg} " +
                    $"-sourcepath \"{srcPath}\" -d \"{classesPath}\" " +
                    $"-encoding UTF-8 -source 1.3 -target 1.3 {debugFlag} " +
                    $"@\"{sourcesList}\"";

                Log("    javac " + args);

                string error;
                int code = RunProcessSync(javacPath, args, out error);
                if (code != 0) throw new Exception($"Ошибка компиляции:\n{error}");

                int classCount = Directory.GetFiles(classesPath, "*.class", SearchOption.AllDirectories).Length;
                SetProgress(70);
                Log($"    Компиляция завершена. Классов: {classCount}");

                SetProgress(80);
                Log("[4/6] Преверификация (preverify.exe)...");
                string preverifyPath = Path.Combine(resPath, "preverify.exe");
                if (!File.Exists(preverifyPath)) throw new Exception("preverify.exe не найден в папке res/");

                List<string> fullClasspath = new List<string> { cldcPath, midpPath };
                fullClasspath.AddRange(userLibs);
                fullClasspath.Add(classesPath);
                string preverifyClasspath = string.Join(";", fullClasspath.Select(p => $"\"{p}\""));

                string prevError;
                int prevCode = RunProcessSync(preverifyPath,
                    $"-classpath {preverifyClasspath} -d \"{verifiedPath}\" \"{classesPath}\"",
                    out prevError);

                if (prevCode != 0) throw new Exception($"Преверификация не удалась:\n{prevError}");

                string mainClassFile = Path.Combine(verifiedPath, fullMainClass.Replace('.', Path.DirectorySeparatorChar) + ".class");
                if (!File.Exists(mainClassFile))
                    throw new Exception($"После преверификации нет класса главного MIDlet: {fullMainClass}");

                SetProgress(85);
                Log("    Преверификация завершена.");

                SetProgress(90);
                Log("[5/6] Копирование ресурсов...");
                int resCount = 0;
                foreach (var f in Directory.GetFiles(srcPath, "*.*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(f).ToLower();
                    if (ext != ".java" && ext != ".class")
                    {
                        string rel = f.Substring(srcPath.Length).TrimStart('\\', '/');
                        string dest = Path.Combine(verifiedPath, rel);

                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        File.Copy(f, dest, true);
                        resCount++;
                    }
                }

                string iconFileName = "";
                if (!string.IsNullOrEmpty(iconPath) && File.Exists(iconPath))
                {
                    iconFileName = Path.GetFileName(iconPath);
                    File.Copy(iconPath, Path.Combine(verifiedPath, iconFileName), true);
                    Log($"     Иконка: {iconFileName}");
                }
                SetProgress(95);
                Log($"    Скопировано файлов: {resCount + (string.IsNullOrEmpty(iconFileName) ? 0 : 1)}");

                Log("[6/6] Создание JAR и JAD...");
                string appName = Path.GetFileName(projectPath.TrimEnd('\\', '/'));

                string iconRef = string.IsNullOrEmpty(iconFileName) ? "" : "/" + iconFileName;
                string midletDesc = $"{appName},{iconRef},{fullMainClass}";
                string jarFileName = $"{appName}_v{version.Replace(" ", "_")}.jar";
                string jadFileName = $"{appName}_v{version.Replace(" ", "_")}.jad";

                string permsLine, optLine;
                bool touchApp;
                BuildPermissions(javaFiles, out permsLine, out optLine, out touchApp);

                string manifestPath = Path.Combine(buildPath, "MANIFEST.MF");
                using (var sw = new StreamWriter(manifestPath, false, new UTF8Encoding(false)))
                {
                    sw.WriteLine("Manifest-Version: 1.0");
                    sw.WriteLine($"MIDlet-Name: {appName}");
                    sw.WriteLine($"MIDlet-Version: {version}");
                    sw.WriteLine($"MIDlet-Vendor: {vendor}");
                    if (!string.IsNullOrEmpty(iconFileName)) sw.WriteLine($"MIDlet-Icon: /{iconFileName}");
                    sw.WriteLine($"MIDlet-1: {midletDesc}");
                    sw.WriteLine("MicroEdition-Configuration: CLDC-1.1");
                    sw.WriteLine("MicroEdition-Profile: MIDP-2.0");
                    if (permsLine != null) sw.WriteLine(permsLine);
                    if (optLine != null) sw.WriteLine(optLine);
                    if (touchApp)
                    {
                        sw.WriteLine("Nokia-MIDlet-On-Screen-Keypad: no");
                        sw.WriteLine("MIDlet-Touch-Support: True");
                    }
                }

                string jarOut = Path.Combine(buildPath, jarFileName);
                string jarError;
                int jarCode = RunProcessSync(jarPath,
                    $"cfm \"{jarOut}\" \"{manifestPath}\" -C \"{verifiedPath}\" .",
                    out jarError);

                if (jarCode != 0) throw new Exception($"Создание JAR не удалось:\n{jarError}");

                long jarSize = new FileInfo(jarOut).Length;
                string jadOut = Path.Combine(buildPath, jadFileName);
                using (var sw = new StreamWriter(jadOut, false, new UTF8Encoding(false)))
                {
                    sw.WriteLine($"MIDlet-Name: {appName}");
                    sw.WriteLine($"MIDlet-Version: {version}");
                    sw.WriteLine($"MIDlet-Vendor: {vendor}");
                    if (!string.IsNullOrEmpty(iconFileName)) sw.WriteLine($"MIDlet-Icon: /{iconFileName}");
                    sw.WriteLine($"MIDlet-1: {midletDesc}");
                    sw.WriteLine($"MIDlet-Jar-URL: {jarFileName}");
                    sw.WriteLine($"MIDlet-Jar-Size: {jarSize}");
                    sw.WriteLine("MicroEdition-Configuration: CLDC-1.1");
                    sw.WriteLine("MicroEdition-Profile: MIDP-2.0");
                    if (permsLine != null) sw.WriteLine(permsLine);
                    if (optLine != null) sw.WriteLine(optLine);
                    if (touchApp)
                    {
                        sw.WriteLine("Nokia-MIDlet-On-Screen-Keypad: no");
                        sw.WriteLine("MIDlet-Touch-Support: True");
                    }
                }

                SetProgress(100);
                Log($"    JAR: build\\{releaseType}\\v{version}\\{jarFileName} ({jarSize} байт)");
                Log($"    JAD: build\\{releaseType}\\v{version}\\{jadFileName}");
                Log("СБОРКА УСПЕШНА!");

                Process.Start(buildPath);
            }
            catch (Exception ex)
            {
                Log($"ОШИБКА: {ex.Message}");
                SetProgress(0);
            }
        }

        /// Ищет класс, наследующий MIDlet, и возвращает его полное имя (пакет берём из package, а не из папки).
        private string FindMainMidletClass(string[] javaFiles)
        {
            foreach (var f in javaFiles)
            {
                string text = File.ReadAllText(f, Encoding.UTF8);
                if (!Regex.IsMatch(text, @"\bclass\s+\w+\s+extends\s+(javax\.microedition\.midlet\.)?MIDlet\b"))
                    continue;

                string cls = Path.GetFileNameWithoutExtension(f);
                var pm = Regex.Match(text, @"^\s*package\s+([\w\.]+)\s*;", RegexOptions.Multiline);
                string pkg = pm.Success ? pm.Groups[1].Value : "";
                return string.IsNullOrEmpty(pkg) ? cls : pkg + "." + cls;
            }
            throw new Exception("В src/ не найден класс, наследующий MIDlet — запускать на телефоне нечего.");
        }

        /// Собирает MIDlet-Permissions по исходникам: сеть обязательна, файлы и https — опциональны.
        private void BuildPermissions(string[] javaFiles, out string permsLine, out string optLine, out bool touchApp)
        {
            string allSrc = string.Join("\n", javaFiles.Select(f => File.ReadAllText(f)));

            var perms = new List<string>();
            var opt = new List<string>();

            if (allSrc.Contains("Connector.open"))
            {
                perms.Add("javax.microedition.io.Connector.http");
                opt.Add("javax.microedition.io.Connector.https");
                opt.Add("javax.microedition.io.Connector.ssl");
            }
            if (allSrc.Contains("FileConnection") || allSrc.Contains("javax.microedition.io.file"))
            {
                opt.Add("javax.microedition.io.Connector.file.read");
                opt.Add("javax.microedition.io.Connector.file.write");
            }

            permsLine = perms.Count > 0 ? "MIDlet-Permissions: " + string.Join(",", perms) : null;
            optLine = opt.Count > 0 ? "MIDlet-Permissions-Opt: " + string.Join(",", opt) : null;
            touchApp = allSrc.Contains("pointerPressed") || allSrc.Contains("pointerDragged");
        }

        private List<string> GetLibraries()
        {
            List<string> libs = new List<string>();

            string projectLib = Path.Combine(projectPath, "lib");

            if (Directory.Exists(projectLib))
            {
                string[] jarFiles = Directory.GetFiles(projectLib, "*.jar", SearchOption.AllDirectories);

                foreach (string jar in jarFiles)
                {
                    if (File.Exists(jar) && new FileInfo(jar).Length > 0)
                    {
                        libs.Add(jar);
                    }
                }
            }

            string[] knownLibs = { "jsr82.jar", "btapi.jar", "jsr82-api.jar", "mmapi.jar", "wma20.jar" };
            foreach (string libName in knownLibs)
            {
                string resLib = Path.Combine(resPath, libName);
                if (File.Exists(resLib) && !libs.Any(l => Path.GetFileName(l).Equals(libName, StringComparison.OrdinalIgnoreCase)))
                {
                    libs.Add(resLib);
                }
            }

            return libs;
        }
        #endregion

        #region Helpers
        private void SetProgress(int value)
        {
            if (progressBar1.InvokeRequired)
                progressBar1.Invoke(new Action(() => progressBar1.Value = value));
            else
                progressBar1.Value = value;
        }

        private void Log(string msg)
        {
            Action append = () => {
                richTextBox1.AppendText(msg + Environment.NewLine);
                richTextBox1.ScrollToCaret();
            };

            if (richTextBox1.InvokeRequired)
                richTextBox1.Invoke(append);
            else
                append();
        }

        /// Читает ОБА потока асинхронно: иначе процесс может зависнуть, заполнив буфер stdout.
        private int RunProcessSync(string file, string args, out string error)
        {
            var psi = new ProcessStartInfo(file, args)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.Default,
                StandardErrorEncoding = Encoding.Default,
                CreateNoWindow = true,
                WorkingDirectory = projectPath
            };
            using (var p = Process.Start(psi))
            {
                var sbOut = new StringBuilder();
                var sbErr = new StringBuilder();
                p.OutputDataReceived += (s, e) => { if (e.Data != null) sbOut.AppendLine(e.Data); };
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) sbErr.AppendLine(e.Data); };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                p.WaitForExit();
                error = sbErr.Length > 0 ? sbErr.ToString() : sbOut.ToString();
                return p.ExitCode;
            }
        }

        /// OneDrive/антивирус любят держать файлы: пробуем удалить папку сборки несколько раз.
        private void DeleteDirectorySafe(string path)
        {
            if (!Directory.Exists(path)) return;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    foreach (var f in Directory.GetFiles(path, "*.*", SearchOption.AllDirectories))
                        File.SetAttributes(f, FileAttributes.Normal);
                    Directory.Delete(path, true);
                    return;
                }
                catch (IOException) { Thread.Sleep(250); }
                catch (UnauthorizedAccessException) { Thread.Sleep(250); }
            }
            throw new Exception("Не удалось очистить папку сборки (занята другим процессом?):\n" + path);
        }

        private string FindJDK8()
        {
            if (!string.IsNullOrEmpty(manualJdkPath) && File.Exists(Path.Combine(manualJdkPath, "bin", "javac.exe")))
            {
                return manualJdkPath;
            }

            string javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
            if (!string.IsNullOrEmpty(javaHome))
            {
                javaHome = javaHome.Trim(' ', '"');
                if (Directory.Exists(javaHome) && File.Exists(Path.Combine(javaHome, "bin", "javac.exe")))
                {
                    return javaHome;
                }
            }

            string[] bases = {
                @"C:\Program Files\Java",
                @"C:\Program Files (x86)\Java",
                @"C:\Program Files\ojdkbuild",
                @"C:\Program Files\Eclipse Foundation",
                @"C:\Program Files\Zulu",
                @"C:\Program Files\Adoptium",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ojdkbuild")
            };

            string[] patterns = {
                "jdk1.8*",
                "jdk-8*",
                "java-1.8*",
                "jdk8*"
            };

            foreach (var b in bases)
            {
                if (Directory.Exists(b))
                {
                    foreach (var pattern in patterns)
                    {
                        try
                        {
                            var dirs = Directory.GetDirectories(b, pattern);
                            foreach (var d in dirs)
                            {
                                if (File.Exists(Path.Combine(d, "bin", "javac.exe")))
                                {
                                    return d;
                                }
                            }
                        }
                        catch (UnauthorizedAccessException)
                        {
                            // Игнорируем папки, к которым нет доступа, и идем дальше
                        }
                    }
                }
            }

            return null;
        }

        private void TryDetectAppInfo()
        {
            string srcPath = Path.Combine(projectPath, "src");
            if (!Directory.Exists(srcPath)) return;

            try
            {
                string[] files = Directory.GetFiles(srcPath, "*.java", SearchOption.AllDirectories);
                if (files.Length == 0) return;
                string main = FindMainMidletClass(files);
                Log($"Проект: {Path.GetFileName(projectPath)} | исходников: {files.Length} | MIDlet: {main}");
            }
            catch (Exception ex)
            {
                Log("Автоопределение: " + ex.Message);
            }
        }
        #endregion

        private void button4_Click(object sender, EventArgs e)
        {
            string buildsPath = Path.Combine(projectPath, "build");
            if (Directory.Exists(buildsPath))
                Process.Start(buildsPath);
            else
                MessageBox.Show("Папка build ещё не создана.", "Инфо", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}