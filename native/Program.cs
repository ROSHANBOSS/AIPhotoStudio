using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace AIPhotoStudio
{
    internal static class Program
    {
        internal static string RegistryRoot;
        internal const string Version = "0.5.1-dev.66";
#if STABLE || PUBLIC_PORTABLE
        internal const string Channel = "stable";
#else
        internal const string Channel = "development";
#endif
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string dataRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AIPhotoStudio", "Preview", "Data");
#if STABLE || PUBLIC_PORTABLE
            dataRoot = Path.Combine(dataRoot, "0.5");
#endif
            try
            {
                int index=0;
                if(args.Length>=2&&args[0]=="--data-root"&&Path.IsPathRooted(args[1])){dataRoot=Path.GetFullPath(args[1]);index=2;}
                RegistryRoot=dataRoot;
                if(args.Length>=index+2&&args[index]=="--registry-root"&&Path.IsPathRooted(args[index+1])){RegistryRoot=Path.GetFullPath(args[index+1]);index+=2;}
                if(StudioWorkspace.IncompleteLibrary(dataRoot)||File.Exists(Path.Combine(dataRoot,"recovery-point.json")))
                    throw new IOException("请选择已校验的图库目录，或在“图库与空间”中恢复备份。\nChoose a verified library or restore a backup in Library & storage.");
                string photo=args.Length==index+1?Path.GetFullPath(args[index]):null;
                if(args.Length!=index&&(photo==null||!ExplorerOpen.ValidPath(photo)))
                    throw new ArgumentException("使用 AIPhotoStudio.exe [--data-root 绝对目录] [照片文件] 启动。\nUsage: AIPhotoStudio.exe [--data-root absolute-directory] [photo]");
                string scope=ExplorerOpen.Scope(dataRoot)+"-library",registry=ExplorerOpen.Scope(RegistryRoot)+"-recent";
                if(photo!=null&&index==0&&ExplorerOpen.Forward(registry,photo,false))return 0;
                bool first;
                using(var instance=new Mutex(true,@"Local\"+scope,out first)){
                    if(!first){
                        if(ExplorerOpen.Forward(scope,photo,true))return 0;
                        throw new IOException("已有窗口未响应，请稍后重试。\nThe existing window is busy. Please try again.");
                    }
                    using (var workspace = new StudioWorkspace(StudioWorkspace.ChannelDirectory(dataRoot, Channel)))
                    using (var window = new StudioWindow(workspace, dataRoot))
                    {
                        window.ConfigureExplorer(scope,registry,photo);
                        Application.Run(window);
                        return window.StartupFailed ? 1 : 0;
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.GetBaseException().Message, "AIPhotoStudio 启动失败 / Startup failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
    }

    internal sealed class StudioWindow : Form
    {
        private const string Home = "https://studio.aiphoto.invalid/index.html";
        private readonly WebView2 view;
        private readonly StudioBridge bridge;
        private readonly string userData;
        private bool closing;
        private string closeTicket;
        private bool closeApproved;
        internal void ConfigureExplorer(string scope,string registry,string photo)
        {
            if(!ExplorerOpen.SetProp(Handle,scope,new IntPtr(1))||!ExplorerOpen.SetProp(Handle,registry,new IntPtr(1)))
                throw new IOException("无法注册本机窗口。\nCould not register the local window.");
            bridge.QueueExplorerFile(photo);
        }
        protected override void WndProc(ref Message message)
        {
            if(message.Msg==ExplorerOpen.CopyData&&message.LParam!=IntPtr.Zero&&bridge!=null&&!closing){
                string file=ExplorerOpen.Read(message.LParam);
                if(file!=null){
                    if(file.Length>0)bridge.QueueExplorerFile(file);
                    if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
                    Activate();
                    if(view.CoreWebView2!=null&&view.CoreWebView2.Source==Home)
                        view.CoreWebView2.ExecuteScriptAsync("window.dispatchEvent(new Event('aiphotoExplorerOpen'))");
                    message.Result=new IntPtr(1);return;
                }
            }
            base.WndProc(ref message);
        }
        internal void DraftCloseResult(string ticket,bool allow)
        {
            if(ticket==null||ticket!=closeTicket)return;
            closeTicket=null;
            if(allow){closeApproved=true;BeginInvoke((Action)Close);}
            else {Activate();view.Focus();}
        }
        private bool english;
        internal void ApplyLanguage(bool useEnglish)
        {
            english=useEnglish;
            Text="AIPhotoStudio"+(Program.Channel=="development"?(english?" · Development":" · 开发版"):
                Program.Version.Contains("-")?(english?" · Public preview":" · 公开预览版"):"");
        }
        internal bool StartupFailed { get; private set; }

        internal StudioWindow(StudioWorkspace workspace, string dataRoot)
        {
            ApplyLanguage(workspace.ReadLanguage().language=="en");
            ClientSize = new Size(1340, 840);
            MinimumSize = new Size(900, 620);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Color.FromArgb(30, 32, 33);
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            userData = Path.Combine(StudioWorkspace.ChannelDirectory(dataRoot, Program.Channel), "Cache", "WebView2");
            view = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = BackColor };
            Controls.Add(view);
            bridge = new StudioBridge(this, workspace, dataRoot);
            Shown += async delegate
            {
                try { await InitializeView(); }
                catch (Exception ex)
                {
                    if (closing) return;
                    StartupFailed = true;
                    string hint = ex is FileNotFoundException && !File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ui","index.html")) ?
                        "请重新解压完整便携包，或重新运行安装程序。" : "请检查 Microsoft Edge WebView2 Runtime 和本账户的数据目录是否可用。";
                    if(english)hint=ex is FileNotFoundException?"Extract the complete portable package or run Setup again.":"Check the Microsoft Edge WebView2 Runtime and access to your data folder.";
                    string reason=ex.GetBaseException().Message;
                    MessageBox.Show(this, (english?"The editor could not start. ":"桌面界面启动失败。")+hint+"\n\n"+(english?NativeMessages.Translate(reason):reason), Text);
                    Close();
                }
            };
            FormClosing += async delegate(object sender,FormClosingEventArgs e) {
                if(closeApproved||view.CoreWebView2==null||view.CoreWebView2.Source!=Home){closing=true;bridge.Stop();return;}
                e.Cancel=true;
                if(closeTicket!=null)return;
                string ticket=closeTicket=Guid.NewGuid().ToString("N");
                try{
                    string hooked=await view.CoreWebView2.ExecuteScriptAsync("typeof window.aiphotoCloseDrafts==='function'&&(window.aiphotoCloseDrafts('"+ticket+"'),true)");
                    if(hooked!="true")DraftCloseResult(ticket,true);
                }catch{closeTicket=null;if(!IsDisposed){closeApproved=true;BeginInvoke((Action)Close);}}
            };
        }

        private async Task InitializeView()
        {
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui");
            if (!File.Exists(Path.Combine(folder, "index.html"))) throw new FileNotFoundException("程序目录缺少 ui/index.html，请从完整安装包启动。");
            var environment = await CoreWebView2Environment.CreateAsync(null, userData, null);
            await view.EnsureCoreWebView2Async(environment);
            var core = view.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.SetVirtualHostNameToFolderMapping("studio.aiphoto.invalid", folder, CoreWebView2HostResourceAccessKind.Deny);
#if !STABLE
            try{
                var images=new OverviewImages();
                images.Attach(core,environment,Home);
                bridge.Overview=images;
            }
            catch(NotImplementedException){ /* Older runtime, continue with PNG. */ }
            catch(System.Runtime.InteropServices.COMException){ /* PNG does not require a resource filter. */ }
#endif
            core.NavigationStarting += delegate(object sender, CoreWebView2NavigationStartingEventArgs e) { if (e.Uri != Home) e.Cancel = true; };
            core.NewWindowRequested += delegate(object sender, CoreWebView2NewWindowRequestedEventArgs e) { e.Handled = true; };
            core.PermissionRequested += delegate(object sender, CoreWebView2PermissionRequestedEventArgs e) { e.State = CoreWebView2PermissionState.Deny; };
            core.DownloadStarting += delegate(object sender, CoreWebView2DownloadStartingEventArgs e) { e.Cancel = true; };
            core.WebMessageReceived += async delegate(object sender, CoreWebView2WebMessageReceivedEventArgs e)
            {
                if (closing || e.Source != Home) return;
                string frame=null;
                string response = await bridge.Receive(e.WebMessageAsJson,url=>frame=url);
                if (!closing && !IsDisposed && core.Source == Home){
#if !STABLE
                    if(frame!=null&&bridge.Overview!=null)bridge.Overview.Share(core,environment,frame);
#endif
                    core.PostWebMessageAsJson(response);
                }
            };
            core.Navigate(Home);
        }
    }
}
