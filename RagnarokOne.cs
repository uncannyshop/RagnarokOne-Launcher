using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;


[assembly: System.Reflection.AssemblyTitle("Ragnarok One Launcher")]
[assembly: System.Reflection.AssemblyDescription("Official auto-patcher and game launcher for Ragnarok One")]
[assembly: System.Reflection.AssemblyCompany("Ragnarok One")]
[assembly: System.Reflection.AssemblyProduct("Ragnarok One")]
[assembly: System.Reflection.AssemblyCopyright("Copyright 2026 Ragnarok One")]
[assembly: System.Reflection.AssemblyVersion("1.1.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.1.0.0")]
namespace RagnarokOneLauncher
{
    public class ManifestFile
    {
        public string path { get; set; }
        public long size { get; set; }
        public string sha256 { get; set; }
    }

    public class Manifest
    {
        public string name { get; set; }
        public string version { get; set; }
        public string base_url { get; set; }
        public List<ManifestFile> files { get; set; }
    }

    public class MainForm : Form
    {
        // === EDIT THESE 3 LINES IF NEEDED ===
        private const string MANIFEST_URL = "https://strongph.xyz/ragnarok-one/manifest.json";
        private const string GAME_EXE = "RagnarokOneGame.exe";
        private const string GAME_ARGS = "1rag1";
        private const int PARALLEL_DOWNLOADS = 8;

        private PictureBox pbBanner;
        private Label lblStatus;
        private Label lblFile;
        private ProgressBar pbTotal;
        private ProgressBar pbFile;
        private Button btnPlay;
        private Button btnRetry;
        private string appDir;

        public MainForm()
        {
            appDir = AppDomain.CurrentDomain.BaseDirectory;
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = 16;
            ServicePointManager.Expect100Continue = false;

            Text = "Ragnarok One Launcher";
            ClientSize = new Size(640, 495);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = Color.FromArgb(15, 19, 28);
            ForeColor = Color.White;

            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            pbBanner = new PictureBox();
            pbBanner.Location = new Point(0, 0);
            pbBanner.Size = new Size(640, 340);
            pbBanner.SizeMode = PictureBoxSizeMode.Zoom;
            pbBanner.BackColor = Color.FromArgb(15, 19, 28);
            try
            {
                string bp = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "banner.jpg"); if (File.Exists(bp)) pbBanner.Image = Image.FromFile(bp);
            }
            catch { }
            Controls.Add(pbBanner);

            lblStatus = new Label();
            lblStatus.Text = "Checking for updates...";
            lblStatus.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            lblStatus.ForeColor = Color.FromArgb(240, 206, 118);
            lblStatus.Location = new Point(22, 352);
            lblStatus.Size = new Size(596, 20);
            Controls.Add(lblStatus);

            pbTotal = new ProgressBar();
            pbTotal.Location = new Point(22, 376);
            pbTotal.Size = new Size(460, 22);
            pbTotal.Minimum = 0;
            pbTotal.Maximum = 100;
            Controls.Add(pbTotal);

            lblFile = new Label();
            lblFile.Text = "";
            lblFile.Font = new Font("Segoe UI", 8.5f);
            lblFile.ForeColor = Color.LightGray;
            lblFile.Location = new Point(22, 408);
            lblFile.Size = new Size(460, 18);
            Controls.Add(lblFile);

            pbFile = new ProgressBar();
            pbFile.Location = new Point(22, 430);
            pbFile.Size = new Size(460, 14);
            pbFile.Minimum = 0;
            pbFile.Maximum = 100;
            Controls.Add(pbFile);

            btnPlay = new Button();
            btnPlay.Text = "PLAY";
            btnPlay.Font = new Font("Segoe UI", 12, FontStyle.Bold);
            btnPlay.Location = new Point(496, 376);
            btnPlay.Size = new Size(122, 68);
            btnPlay.BackColor = Color.FromArgb(46, 160, 67);
            btnPlay.ForeColor = Color.White;
            btnPlay.FlatStyle = FlatStyle.Flat;
            btnPlay.FlatAppearance.BorderSize = 0;
            btnPlay.Enabled = false;
            btnPlay.Click += BtnPlay_Click;
            Controls.Add(btnPlay);

            btnRetry = new Button();
            btnRetry.Text = "RETRY";
            btnRetry.Font = new Font("Segoe UI", 9f);
            btnRetry.Location = new Point(496, 452);
            btnRetry.Size = new Size(122, 28);
            btnRetry.BackColor = Color.FromArgb(55, 62, 74);
            btnRetry.ForeColor = Color.White;
            btnRetry.FlatStyle = FlatStyle.Flat;
            btnRetry.FlatAppearance.BorderSize = 0;
            btnRetry.Visible = false;
            btnRetry.Click += delegate { StartPatch(); };
            Controls.Add(btnRetry);

            Shown += delegate { StartPatch(); };
        }

        private void StartPatch()
        {
            btnPlay.Enabled = false;
            btnRetry.Visible = false;
            pbTotal.Value = 0;
            pbFile.Value = 0;
            lblStatus.Text = "Connecting to patch server...";
            lblFile.Text = "";

            Thread t = new Thread(RunPatch);
            t.IsBackground = true;
            t.Start();
        }

        private void RunPatch()
        {
            try
            {
                string json;
                using (WebClient wc = new WebClient())
                {
                    wc.Headers.Add("Cache-Control", "no-cache");
                    json = wc.DownloadString(MANIFEST_URL + "?t=" + DateTime.UtcNow.Ticks);
                }

                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = int.MaxValue;
                Manifest manifest = ser.Deserialize<Manifest>(json);

                if (manifest == null || manifest.files == null)
                    throw new Exception("Invalid manifest.json format.");

                string manifestDir = MANIFEST_URL.Substring(0, MANIFEST_URL.LastIndexOf('/') + 1);
                string baseUrl = manifestDir + (manifest.base_url ?? "client/");
                if (!baseUrl.EndsWith("/")) baseUrl += "/";

                List<ManifestFile> toDownload = new List<ManifestFile>();
                object listLock = new object();
                int checkedCount = 0;
                int totalCheck = manifest.files.Count;
                int lastTick = 0;

                Parallel.ForEach(
                    manifest.files,
                    new ParallelOptions { MaxDegreeOfParallelism = 4 },
                    delegate (ManifestFile mf)
                    {
                        if (mf.path.Equals("RagnarokOne.exe", StringComparison.OrdinalIgnoreCase))
                        {
                            Interlocked.Increment(ref checkedCount);
                            return;
                        }

                        string localPath = Path.Combine(appDir, mf.path.Replace('/', Path.DirectorySeparatorChar));
                        bool needsDownload = true;
                        if (File.Exists(localPath))
                        {
                            FileInfo fi = new FileInfo(localPath);
                            if (fi.Length == mf.size)
                            {
                                if (ComputeSha256(localPath).Equals(mf.sha256, StringComparison.OrdinalIgnoreCase))
                                    needsDownload = false;
                            }
                        }

                        if (needsDownload)
                        {
                            lock (listLock) { toDownload.Add(mf); }
                        }

                        int c = Interlocked.Increment(ref checkedCount);
                        int now = Environment.TickCount;
                        if (c == totalCheck || unchecked(now - lastTick) >= 120)
                        {
                            lastTick = now;
                            SetUI(string.Format("Verifying files ({0}/{1})...", c, totalCheck), mf.path,
                                (int)(c * 100L / Math.Max(1, totalCheck)), 0, false, false);
                        }
                    });

                if (toDownload.Count == 0)
                {
                    SetUI(string.Format("Ready! Version {0}", manifest.version), "All files are up to date.", 100, 100, true, false);
                    return;
                }

                // Download largest files first so all 8 threads stay busy
                toDownload.Sort(delegate (ManifestFile a, ManifestFile b) { return b.size.CompareTo(a.size); });

                long totalBytes = 0;
                foreach (ManifestFile f in toDownload) totalBytes += f.size;
                long doneBytes = 0;
                int doneFiles = 0;
                int totalFiles = toDownload.Count;
                string latestFile = "";
                object uiLock = new object();
                Stopwatch sw = Stopwatch.StartNew();
                int lastUiTick = 0;

                Parallel.ForEach(
                    toDownload,
                    new ParallelOptions { MaxDegreeOfParallelism = PARALLEL_DOWNLOADS },
                    delegate (ManifestFile mf)
                    {
                        string localPath = Path.Combine(appDir, mf.path.Replace('/', Path.DirectorySeparatorChar));
                        string dir = Path.GetDirectoryName(localPath);
                        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        {
                            lock (uiLock)
                            {
                                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                            }
                        }

                        string tmpPath = localPath + ".tmp";
                        string url = baseUrl + Uri.EscapeUriString(mf.path.Replace("\\", "/"));

                        Exception lastErr = null;
                        for (int attempt = 1; attempt <= 3; attempt++)
                        {
                            long fileBytes = 0;
                            try
                            {
                                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                                req.Timeout = 30000;
                                req.ReadWriteTimeout = 30000;
                                req.KeepAlive = true;
                                req.Proxy = null;

                                using (WebResponse resp = req.GetResponse())
                                using (Stream rs = resp.GetResponseStream())
                                using (FileStream fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
                                {
                                    byte[] buf = new byte[65536];
                                    int read;
                                    while ((read = rs.Read(buf, 0, buf.Length)) > 0)
                                    {
                                        fs.Write(buf, 0, read);
                                        fileBytes += read;
                                        long db = Interlocked.Add(ref doneBytes, read);
                                        int now = Environment.TickCount;
                                        if (unchecked(now - lastUiTick) >= 120)
                                        {
                                            lastUiTick = now;
                                            latestFile = mf.path;
                                            double speed = db / 1048576.0 / Math.Max(0.1, sw.Elapsed.TotalSeconds);
                                            int tPct = (int)(db * 100L / Math.Max(1, totalBytes));
                                            int fPct = (int)(Interlocked.CompareExchange(ref doneFiles, 0, 0) * 100L / Math.Max(1, totalFiles));
                                            SetUI(string.Format("Downloading ({0}/{1}): {2:F1} / {3:F1} MB  [{4:F2} MB/s]",
                                                doneFiles, totalFiles, db / 1048576.0, totalBytes / 1048576.0, speed),
                                                latestFile, Math.Min(100, tPct), Math.Min(100, fPct), false, false);
                                        }
                                    }
                                }

                                if (File.Exists(localPath)) File.Delete(localPath);
                                File.Move(tmpPath, localPath);
                                lastErr = null;
                                break;
                            }
                            catch (Exception ex)
                            {
                                Interlocked.Add(ref doneBytes, -fileBytes);
                                lastErr = ex;
                                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                                Thread.Sleep(400 * attempt);
                            }
                        }

                        if (lastErr != null)
                            throw new Exception("Failed to download " + mf.path + ": " + lastErr.Message);

                        int df = Interlocked.Increment(ref doneFiles);
                        double spd = Interlocked.Read(ref doneBytes) / 1048576.0 / Math.Max(0.1, sw.Elapsed.TotalSeconds);
                        SetUI(string.Format("Downloading ({0}/{1}): {2:F1} / {3:F1} MB  [{4:F2} MB/s]",
                            df, totalFiles, Interlocked.Read(ref doneBytes) / 1048576.0, totalBytes / 1048576.0, spd),
                            mf.path,
                            Math.Min(100, (int)(Interlocked.Read(ref doneBytes) * 100L / Math.Max(1, totalBytes))),
                            Math.Min(100, (int)(df * 100L / Math.Max(1, totalFiles))),
                            false, false);
                    });

                SetUI(string.Format("Update complete! Version {0}", manifest.version), "Ready to play.", 100, 100, true, false);
            }
            catch (AggregateException aex)
            {
                string msg = aex.InnerException != null ? aex.InnerException.Message : aex.Message;
                SetUI("Patch failed: " + msg, "Check your connection and click Retry.", 0, 0, false, true);
            }
            catch (Exception ex)
            {
                SetUI("Patch failed: " + ex.Message, "Check your connection and click Retry.", 0, 0, false, true);
            }
        }

        private string ComputeSha256(string path)
        {
            using (FileStream fs = File.OpenRead(path))
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(fs);
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }

        private void SetUI(string status, string file, int totalPct, int filePct, bool canPlay, bool canRetry)
        {
            if (IsDisposed) return;
            BeginInvoke(new Action(delegate
            {
                lblStatus.Text = status;
                lblFile.Text = file;
                pbTotal.Value = Math.Max(0, Math.Min(100, totalPct));
                pbFile.Value = Math.Max(0, Math.Min(100, filePct));
                btnPlay.Enabled = canPlay;
                btnRetry.Visible = canRetry;
            }));
        }

        private void BtnPlay_Click(object sender, EventArgs e)
        {
            string exePath = Path.Combine(appDir, GAME_EXE);
            if (!File.Exists(exePath))
            {
                MessageBox.Show("Could not find " + GAME_EXE + " in:\n" + appDir, "Ragnarok One", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exePath;
            psi.Arguments = GAME_ARGS;
            psi.WorkingDirectory = appDir;
            Process.Start(psi);
            Close();
        }

        [STAThread]
        public static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}


