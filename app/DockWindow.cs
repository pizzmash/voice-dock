using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

namespace VoiceDock
{
    internal sealed class DockWindow : Window
    {
        readonly Studio studio;
        readonly ChannelView demoSelf=new ChannelView{Id="demo-self",Name="Demo User",Local=true,Avatar=DemoPortraits.Make(3)};
        readonly Forms.NotifyIcon tray;
        readonly System.Drawing.Icon trayIcon;
        readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(130)};
        readonly StackPanel body=new StackPanel(), cards=new StackPanel(), nav=new StackPanel();
        readonly ScrollViewer scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        readonly Dictionary<string,Button> navigation=new Dictionary<string,Button>();
        readonly Dictionary<string,ParticipantControl> strips=new Dictionary<string,ParticipantControl>();
        readonly TextBlock title=Ui.Text("",19,Ui.Ink,true), count=Ui.Text("",12,Ui.Ink,true),
            emptyTitle=Ui.Text("",19,Ui.Ink,true),emptyHint=Ui.Wrapped(""), warning=Ui.Wrapped(""), detailStatus=Ui.Wrapped("");
        readonly Button demo,action,pause;
        readonly Border empty,roster;
        readonly StackPanel actions=Ui.Row();
        FrameworkElement micSection;
        readonly StackPanel mixer=new StackPanel(),settings=new StackPanel(),about=new StackPanel();
        readonly OverlayEditor overlay;
        readonly ContentControl headerAction=new ContentControl{VerticalAlignment=VerticalAlignment.Center};
        readonly TextBlock pauseLabel=Ui.Text("",13,Ui.Ink,true);
        readonly TextBlock micStatus = Ui.Wrapped("");
        bool closing;
        string page="",lastNote;
        internal DockWindow(Studio studio,string displayKey=@"Software\VoiceDock\Display"){
            this.studio=studio;Title="VoiceDock";Width=1150;Height=805;MinWidth=910;MinHeight=650;
            WindowStartupLocation=WindowStartupLocation.CenterScreen;Background=Ui.B(Ui.Canvas);Icon=Ui.Logo();
            FontFamily=new FontFamily("Segoe UI, Yu Gothic UI, Meiryo");FontSize=13;UseLayoutRounding=true;SnapsToDevicePixels=true;
            var shell=Ui.Columns(182,-1);shell.Background=Ui.B(Ui.Dark);
            InstallTitleBar(shell);
            var rail=new DockPanel{Background=Ui.B(Ui.Dark),LastChildFill=true};
            Ui.At(shell,rail,0);
            var brand=Ui.Row(new Image{Source=Icon,Width=35,Height=35},Ui.Text("VoiceDock",23,"#F1F5EB",true).Margin(9));
            var brandBox=brand.Margin(20,24,0,34);DockPanel.SetDock(brandBox,Dock.Top);rail.Children.Add(brandBox);
            var lower=new StackPanel{Margin=new Thickness(12,0,12,16)};
            DockPanel.SetDock(lower,Dock.Bottom);rail.Children.Add(lower);
            nav.Margin=new Thickness(12,0,12,0);rail.Children.Add(nav);
            Nav(Localize.T("ミキサー"),0xE9E9);Nav(Localize.T("OBS オーバーレイ"),0xE7F4);
            Nav(Localize.T("設定"),0xE713,lower);Nav(Localize.T("アプリ情報"),0xE946,lower);
            var workspace=new DockPanel();
            var surface=new Border{Background=Ui.B(Ui.Canvas),CornerRadius=new CornerRadius(12,0,0,0),Child=workspace};
            Ui.At(shell,surface,1);
            var bar=Ui.Columns(-1,0);Ui.At(bar,Ui.Row(Ui.Icon(0xE767,17),title.Margin(10)),0);Ui.At(bar,headerAction,1);
            var top=Ui.Box(bar,"Transparent",0,0,false);top.BorderBrush=Ui.B(Ui.Line);top.BorderThickness=new Thickness(0,0,0,1);
            top.Height=68;top.Padding=new Thickness(30,0,30,0);DockPanel.SetDock(top,Dock.Top);workspace.Children.Add(top);
            scroll.Content=body;body.Margin=new Thickness(30,20,30,20);workspace.Children.Add(scroll);
            pause=Ui.Button("",delegate{studio.PauseLearning=!studio.PauseLearning;Update();});
            pause.Content=Ui.Row(Ui.Icon(0xE769).Margin(0,0,7),pauseLabel);
            demo=Ui.Button(Localize.T("デモを終了"),delegate{studio.SetDemo(false);Update();});
            actions.Children.Add(pause);actions.Children.Add(demo.Margin(8));
            mixer.Children.Add(Ui.Row(Ui.Text(Localize.T("参加者"),17,Ui.Ink,true),Ui.Badge(count,Ui.Rail).Margin(8)));
            warning.Foreground=Ui.B("#F0C69D");mixer.Children.Add(warning.Margin(0,8));
            var axis=ParticipantControl.Layout();axis.Height=50;
            Ui.At(axis,Ui.Text(Localize.T("推定発話レベル"),11,Ui.Muted),0);
            var scale=Ui.Columns(-1,-1,-1);
            for(int n=0;n<3;n++){var t=Ui.Text((n*100)+"%",11,Ui.Muted);t.HorizontalAlignment=n==0?HorizontalAlignment.Left:n==1?HorizontalAlignment.Center:HorizontalAlignment.Right;Ui.At(scale,t,n);}
            Ui.At(axis,Ui.Col(Ui.Text(Localize.T("Discord 適用音量"),12,Ui.Muted),scale.Margin(0,4)),1);
            roster=Ui.Box(Ui.Col(axis,cards),Ui.Paper,18,10,false);mixer.Children.Add(roster.Margin(0,12));
            action=Ui.Button(Localize.T("Discord と連携"),()=>studio.Authorize(),0xE71B,true);action.HorizontalAlignment=HorizontalAlignment.Center;
            var emptyPanel=Ui.Col(Ui.Icon(0xE720,23,Ui.Green),emptyTitle.Margin(0,13,0,6),emptyHint,action.Margin(0,14));
            action.HorizontalAlignment=HorizontalAlignment.Left;empty=Ui.Box(emptyPanel,Ui.Paper,23);mixer.Children.Add(empty);
            overlay=new OverlayEditor(studio,displayKey);BuildSettings();BuildAbout();
            body.Children.Add(mixer);body.Children.Add(overlay);body.Children.Add(settings);body.Children.Add(about);
            Navigate(Localize.T("ミキサー"));
            using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("VoiceDock.ico"))using(var ico=new System.Drawing.Icon(s,new System.Drawing.Size(20,20)))trayIcon=(System.Drawing.Icon)ico.Clone();
            tray=new Forms.NotifyIcon{Icon=trayIcon,Text="VoiceDock",Visible=true,ContextMenuStrip=new Forms.ContextMenuStrip()};
            tray.ContextMenuStrip.Items.Add(Localize.T("VoiceDock を開く"),null,delegate{Restore();});tray.ContextMenuStrip.Items.Add(Localize.T("終了"),null,delegate{closing=true;Close();});
            tray.DoubleClick+=delegate{Restore();};
            Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){if(!closing){e.Cancel=true;Hide();}};
            Closed+=delegate{timer.Stop();tray.Visible=false;tray.ContextMenuStrip.Dispose();tray.Dispose();trayIcon.Dispose();};
            timer.Tick+=delegate{if(IsVisible)Update();};timer.Start();Update();
        }
        void InstallTitleBar(UIElement client){
            WindowChrome.SetWindowChrome(this,new WindowChrome{
                CaptionHeight=32,ResizeBorderThickness=SystemParameters.WindowResizeBorderThickness,
                GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0),UseAeroCaptionButtons=false
            });
            var frame=new DockPanel{Background=Ui.B(Ui.Dark)};
            var caption=new Grid{Height=32,Background=Ui.B(Ui.Dark)};
            var brand=Ui.Row(new Image{Source=Icon,Width=16,Height=16},Ui.Text("VoiceDock",12).Margin(7));
            brand.HorizontalAlignment=HorizontalAlignment.Center;caption.Children.Add(brand);
            var buttons=Ui.Row();buttons.HorizontalAlignment=HorizontalAlignment.Right;
            buttons.Children.Add(CaptionButton("最小化",0xE921,()=>SystemCommands.MinimizeWindow(this)));
            var maximize=CaptionButton("最大化",0xE922,delegate{
                if(WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(this);else SystemCommands.MaximizeWindow(this);
            });
            StateChanged+=delegate{
                bool max=WindowState==WindowState.Maximized;
                maximize.Content=Ui.Icon(max?0xE923:0xE922,10);Ui.Name(maximize,Localize.T(max?"元に戻す":"最大化"));
                frame.Margin=max?SystemParameters.WindowResizeBorderThickness:new Thickness(0);
            };
            buttons.Children.Add(maximize);buttons.Children.Add(CaptionButton("閉じる",0xE8BB,Close));
            caption.Children.Add(buttons);DockPanel.SetDock(caption,Dock.Top);frame.Children.Add(caption);
            frame.Children.Add(client);Content=frame;
        }
        Button CaptionButton(string label,int glyph,Action action){
            var button=Ui.Button(Localize.T(label),action);button.Content=Ui.Icon(glyph,10);
            button.Width=46;button.Height=32;button.Padding=new Thickness(0);button.Background=Brushes.Transparent;
            button.BorderThickness=new Thickness(0);button.ToolTip=Localize.T(label);
            WindowChrome.SetIsHitTestVisibleInChrome(button,true);return button;
        }
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            if (SystemParameters.HighContrast) return;
            var handle = new WindowInteropHelper(this).Handle;
            const int immersiveDarkMode = 20, captionColor = 35, textColor = 36;
            int enabled = 1;
            // COLORREF uses BGR order. The title bar background is #14151A.
            int background = 0x1A1514, foreground = 0xF1EDED;
            DwmSetWindowAttribute(handle, immersiveDarkMode, ref enabled, sizeof(int));
            DwmSetWindowAttribute(handle, captionColor, ref background, sizeof(int));
            DwmSetWindowAttribute(handle, textColor, ref foreground, sizeof(int));
        }
        internal void Restore(){Show();if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;Activate();Update();}
        internal void ExitApp(){closing=true;Close();}
        void Nav(string name,int glyph,StackPanel group=null){
            var button=Ui.Button(name,()=>Navigate(name));button.Content=Ui.Row(Ui.Icon(glyph,17,"#CDE0D3").Margin(0,0,12),Ui.Text(name,14,"#E4EBDF",true));
            button.BorderThickness=new Thickness(0);
            button.FocusVisualStyle=(Style)FindResource("NavigationKeyboardFocus");
            button.HorizontalContentAlignment=HorizontalAlignment.Left;button.Padding=new Thickness(13,11,5,11);
            navigation.Add(name,button);(group??nav).Children.Add(button.Margin(0,0,0,4));
        }
        internal void Navigate(string selected){
            page=selected;
            foreach(var entry in navigation){
                bool on=entry.Key==page;entry.Value.Background=Ui.B(on?Ui.Rail:Ui.Dark);
            }
            mixer.Visibility=page==Localize.T("ミキサー")?Visibility.Visible:Visibility.Collapsed;
            overlay.Visibility=page==Localize.T("OBS オーバーレイ")?Visibility.Visible:Visibility.Collapsed;
            settings.Visibility=page==Localize.T("設定")?Visibility.Visible:Visibility.Collapsed;about.Visibility=page==Localize.T("アプリ情報")?Visibility.Visible:Visibility.Collapsed;
            title.Text=page==Localize.T("ミキサー")?Localize.T("通話ミキサー"):page;
            headerAction.Content=page==Localize.T("ミキサー")?actions:null;
            scroll.ScrollToTop();Update();
        }
        Button DemoStartButton(){
            return Ui.Button(Localize.T("デモで試す"),delegate{studio.SetDemo(true);Navigate(Localize.T("ミキサー"));});
        }
        void OpenMicSettings(){Navigate(Localize.T("設定"));micSection.BringIntoView();}
        bool ConfirmDefaultsReset(){
            var dialog=new Window{
                Owner=this,Title=Localize.T("初期設定にリセットしますか？"),
                WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,
                Width=398,SizeToContent=SizeToContent.Height,FontFamily=FontFamily,FontSize=13,
                AllowsTransparency=true,Background=Brushes.Transparent
            };
            var cancel=Ui.Button(Localize.T("キャンセル"),()=>dialog.DialogResult=false);
            cancel.IsCancel=true;
            var confirm=Ui.Button(Localize.T("リセットして保存"),()=>dialog.DialogResult=true);
            confirm.Background=confirm.BorderBrush=Ui.B("#ED4245");
            confirm.Foreground=Ui.B("#160609");
            var buttons=Ui.Row(cancel,confirm.Margin(9));
            buttons.HorizontalAlignment=HorizontalAlignment.Right;
            dialog.Content=Ui.Box(Ui.Col(Ui.Text(dialog.Title,17,Ui.Ink,true),
                Ui.Wrapped(Localize.T("編集中の変更は破棄されます。")).Margin(0,10),
                buttons.Margin(0,22)),"#26272F",22,12);
            dialog.Loaded+=delegate{cancel.Focus();};
            return dialog.ShowDialog()==true;
        }
        static Grid DefaultAdjustment(string label, Slider slider, TextBlock value){
            var row=Ui.Columns(92,250,86);
            row.HorizontalAlignment=HorizontalAlignment.Left;
            row.Height=30;
            value.HorizontalAlignment=HorizontalAlignment.Right;
            value.FontWeight=FontWeights.SemiBold;
            Ui.At(row,Ui.Text(label),0);
            Ui.At(row,slider,1);
            Ui.At(row,value,2);
            return row;
        }
        void BuildSettings(){
            var c=studio.Defaults;
            var on=new CheckBox{Content=Localize.T("自動音量補正を有効にする"),IsChecked=c.Auto};
            var target=new Slider{Minimum=-40,Maximum=-8,Value=c.TargetDb};Ui.Name(target,Localize.T("初期目標レベル"));
            var trim=new Slider{Minimum=-60,Maximum=24,Value=c.ManualDb};Ui.Name(trim,Localize.T("初期手動調整"));
            var t=Ui.Text(c.TargetDb+" dBFS");var m=Ui.Text(c.ManualDb+" dB");
            var failure=Ui.Wrapped(Localize.T("保存できませんでした。もう一度お試しください。"));
            failure.Foreground=Ui.B("#FF878A");failure.Visibility=Visibility.Collapsed;
            var save=new Button{Content=Localize.T("保存"),MinWidth=82};
            Ui.Name(save,Localize.T("保存"));
            Action refresh=delegate{
                t.Text=target.Value.ToString("0")+" dBFS";
                m.Text=trim.Value.ToString("+0;-0;0")+" dB";
                bool dirty=on.IsChecked!=c.Auto || target.Value!=c.TargetDb || trim.Value!=c.ManualDb;
                save.IsEnabled=dirty;
                save.Background=Ui.B(dirty?"#BCB0EF":"#313239");
                save.Foreground=Ui.B(dirty?"#211A36":Ui.Ink);
                save.Cursor=dirty?System.Windows.Input.Cursors.Hand:System.Windows.Input.Cursors.Arrow;
            };
            Action<ChannelSettings> commit=value=>{
                if(!studio.SetDefaults(value)){failure.Visibility=Visibility.Visible;return;}
                failure.Visibility=Visibility.Collapsed;
                c=studio.Defaults;
                on.IsChecked=c.Auto;target.Value=c.TargetDb;trim.Value=c.ManualDb;
                refresh();
            };
            target.ValueChanged+=delegate{refresh();};trim.ValueChanged+=delegate{refresh();};
            on.Checked+=delegate{refresh();};on.Unchecked+=delegate{refresh();};
            save.Click+=delegate{
                var v=studio.Defaults;v.Auto=on.IsChecked==true;v.TargetDb=target.Value;v.ManualDb=trim.Value;
                commit(v);
            };
            var reset=Ui.Button(Localize.T("初期設定にリセット"),delegate{
                if(!ConfirmDefaultsReset())return;
                var initial=new ChannelSettings();
                var v=studio.Defaults;v.Auto=initial.Auto;v.TargetDb=initial.TargetDb;v.ManualDb=initial.ManualDb;
                commit(v);
            });
            reset.Background=Ui.B(Ui.Rail);
            reset.BorderThickness=new Thickness(0);
            reset.Foreground=Ui.B("#F87E7A");
            refresh();
            settings.Children.Add(Ui.Box(Ui.Col(Ui.Text(Localize.T("参加者の初期設定"),17,Ui.Ink,true),on.Margin(0,14),
                DefaultAdjustment(Localize.T("目標レベル"),target,t).Margin(0,6),
                DefaultAdjustment(Localize.T("手動調整"),trim,m),
                Ui.Row(save,reset.Margin(9)).Margin(0,10),failure.Margin(0,6))));
            BuildMicSettings();
            const string run=@"Software\Microsoft\Windows\CurrentVersion\Run";
            var startup=new CheckBox{Content=Localize.T("Windows サインイン時に通知領域で起動")};
            try{using(var r=Registry.CurrentUser.OpenSubKey(run))startup.IsChecked=r!=null&&r.GetValue("VoiceDock")!=null;}catch(UnauthorizedAccessException){startup.IsEnabled=false;}
            startup.Click+=delegate{try{using(var r=Registry.CurrentUser.CreateSubKey(run)){
                if(startup.IsChecked==true)r.SetValue("VoiceDock","\""+System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName+"\" --tray");else r.DeleteValue("VoiceDock",false);
            }}catch(Exception){startup.IsChecked=!(startup.IsChecked==true);MessageBox.Show(this,Localize.T("Windows の起動設定を保存できませんでした。"),"VoiceDock");}};
            settings.Children.Add(Ui.Box(Ui.Col(Ui.Text(Localize.T("起動と常駐"),17,Ui.Ink,true),startup.Margin(0,12),Ui.Wrapped(Localize.T("ウィンドウを閉じると通知領域で動作します。停止するにはトレイメニューの「終了」を選んでください。")).Margin(0,10))).Margin(0,12));
            var auth=Ui.Button(Localize.T("Discord と連携"),()=>studio.Authorize(),0xE71B);auth.HorizontalAlignment=HorizontalAlignment.Left;
            settings.Children.Add(Ui.Box(Ui.Col(Ui.Text(Localize.T("Discord 連携"),17,Ui.Ink,true),auth.Margin(0,10))).Margin(0,12));
            settings.Children.Add(Ui.Box(Ui.Row(Ui.Text(Localize.T("デモモード")),DemoStartButton().Margin(12))).Margin(0,12));
        }
        void BuildMicSettings(){
            var previous = studio.MicSettings;
            var enable = new CheckBox { Content = Localize.T("配信マイクの自動調整"), IsChecked = previous.Enabled };
            var port = new TextBox { Text = previous.Port.ToString(), Width = 72 };
            var password = new PasswordBox { Width = 170 };
            try { password.Password = previous.Password(); } catch (System.Security.Cryptography.CryptographicException) { }
            catch (FormatException) { }
            var microphone = new TextBox { Text = previous.Microphone, Width = 200 };
            var error = Ui.Wrapped("");
            Button choose = null;
            choose = Ui.Button(Localize.T("OBS から選択"), async delegate {
                int number;
                if (!Int32.TryParse(port.Text, out number) || number < 1 || number > 65535) {
                    error.Text = Localize.T("OBS のポート番号を確認してください。"); return;
                }
                choose.IsEnabled = false;
                error.Text = Localize.T("OBS の入力を取得中…");
                try {
                    var config = new ObsMicSettings { Port = number };
                    config.SetPassword(password.Password);
                    var names = await ObsMicConnection.ListMixerInputs(config);
                    error.Text = names.Count == 0 ? Localize.T("OBS の音声ミキサーに入力がありません。") : "";
                    if (names.Count == 0 || !choose.IsVisible || !IsActive) return;
                    var menu = new ContextMenu { PlacementTarget = choose,
                        Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                        MinWidth = microphone.ActualWidth };
                    if (!SystemParameters.HighContrast)
                        menu.Style = (Style)FindResource("ObsInputMenu");
                    foreach (string inputName in names) {
                        string selection = inputName;
                        var item = new MenuItem { Header = selection, IsCheckable = true, IsChecked = selection == microphone.Text };
                        item.Click += delegate { microphone.Text = selection; };
                        menu.Items.Add(item);
                    }
                    menu.IsOpen = true;
                } catch (System.Net.WebSockets.WebSocketException) {
                    error.Text = Localize.T("OBS のポートとパスワードを確認してください。");
                } catch (IOException) {
                    error.Text = Localize.T("OBS のポートとパスワードを確認してください。");
                } catch (OperationCanceledException) {
                    error.Text = Localize.T("OBS からの応答がありません。");
                } catch (System.Security.Cryptography.CryptographicException) {
                    error.Text = Localize.T("パスワードを保存できませんでした。");
                } finally { choose.IsEnabled = true; }
            });
            var apply = Ui.Button(Localize.T("適用"), delegate {
                int number;
                Int32.TryParse(port.Text, out number);
                var config = new ObsMicSettings { Enabled = enable.IsChecked == true, Port = number,
                    Microphone = microphone.Text };
                if (config.Enabled && !config.Valid()) { error.Text = Localize.T("ポートとマイク入力名を指定してください。"); return; }
                try { config.SetPassword(password.Password); }
                catch (System.Security.Cryptography.CryptographicException) { error.Text = Localize.T("パスワードを保存できませんでした。"); return; }
                studio.ConfigureMic(config);
                error.Text = "";
            });
            micSection=Ui.Box(Ui.Col(enable,
                Ui.Wrapped(Localize.T("OBS の WebSocket サーバーを有効にし、音声ミキサーに表示されるマイク入力名を指定してください。")).Margin(0,8),
                Ui.Row(Ui.Text(Localize.T("ポート")),port.Margin(8),Ui.Text(Localize.T("パスワード")).Margin(12),password.Margin(8)).Margin(0,8),
                Ui.Row(Ui.Text(Localize.T("マイク入力")),microphone.Margin(8),choose.Margin(8)).Margin(0,8),
                Ui.Row(apply,micStatus.Margin(8)).Margin(0,10),error)).Margin(0,12);settings.Children.Add(micSection);
        }
        void BuildAbout(){
            about.Children.Add(Ui.Box(Ui.Col(Ui.Row(new Image{Source=Icon,Width=52,Height=52},Ui.Col(Ui.Text("VoiceDock",24,Ui.Ink,true),Ui.Text("Version 0.3.4   ·   Windows x64",12,Ui.Muted)).Margin(14)),
                Ui.Wrapped(Localize.T("Discord の通話音量を単独発話から推定し、参加者ごとの音量設定に反映します。")).Margin(0,14))));
            about.Children.Add(Ui.Box(Ui.Col(Ui.Text(Localize.T("接続の診断"),16,Ui.Ink,true),detailStatus.Margin(0,10))).Margin(0,12));
        }
        internal static string ConnectionState(string rpc,bool demo){
            if(demo)return "デモモード";
            if(rpc.Contains("再接続"))return "再接続中";
            if(rpc.Contains("接続済み"))return rpc.Contains("通話中")?"通話中":"通話待機中";
            if(rpc.Contains("認証を更新中")||rpc.Contains("VoiceDock を認証してください"))return "認証中";
            if(rpc.Contains("認証")||rpc.Contains("権限"))return "認証待ち";
            if(rpc.Contains("起動を待")||rpc.Contains("未起動"))return "Discord 起動待ち";
            if(rpc.Contains("エラー")||rpc.Contains("応答形式")||rpc.Contains("不正"))return "接続エラー";
            if(rpc.Contains("アダプター")||rpc.Contains("PCM未接続"))return "開発用入力";
            if(rpc.Contains("接続待機"))return "再接続中";
            return "接続を確認中";
        }
        internal static string MixerStatus(string diagnostic){
            // Keep routine recovery details in About, including when a real error
            // and a participant's pending restoration share one status segment.
            if(!diagnostic.Contains("復元"))return diagnostic;
            return String.Join(" / ",diagnostic.Split(new[]{" / "},StringSplitOptions.RemoveEmptyEntries)
                .Select(s=>s.Replace("退出者の設定は再参加時に復元します。","").Trim())
                .Where(s=>s.Length>0 && !s.StartsWith("復元待ち ",StringComparison.Ordinal)
                    && s!="元のDiscord設定の復元待ちです。"
                    && !(s.StartsWith("元の設定 ",StringComparison.Ordinal) && s.EndsWith("人分は次回の接続時に復元します。",StringComparison.Ordinal))));
        }
        internal void Update(){
            micStatus.Text = Localize.T(studio.MicStatus);
            var rows=studio.Snapshot();string diagnostic=studio.SourceStatus;
            string raw=MixerStatus(diagnostic);bool demoMode=studio.Demo;
            string state=Localize.Diagnostic(ConnectionState(raw.Split(new[]{" / "},StringSplitOptions.None)[0],demoMode));
            demo.Visibility=demoMode?Visibility.Visible:Visibility.Collapsed;
            detailStatus.Text=Localize.Diagnostic(diagnostic);
            pauseLabel.Text=studio.PauseLearning?Localize.T("測定を再開"):Localize.T("測定を一時停止");Ui.Name(pause,pauseLabel.Text);
            pause.IsEnabled=rows.Any(r=>!r.Local);
            pause.Visibility=rows.Length==0?Visibility.Collapsed:Visibility.Visible;
            if(page==Localize.T("OBS オーバーレイ"))overlay.Refresh(rows);
            if(demoMode && !rows.Any(v=>v.Local))
                rows=(new[]{demoSelf}).Concat(rows).ToArray();
            count.Text=rows.Length.ToString();roster.Visibility=rows.Length==0?Visibility.Collapsed:Visibility.Visible;
            empty.Visibility=rows.Length==0?Visibility.Visible:Visibility.Collapsed;
            emptyTitle.Text=state==Localize.T("認証待ち")?Localize.T("Discord と連携しましょう"):state==Localize.T("Discord 起動待ち")?Localize.T("Discord を起動してください"):state==Localize.T("通話待機中")?Localize.T("通話への参加を待っています"):state==Localize.T("通話中")?Localize.T("通話相手を待っています"):state;
            emptyHint.Text=state==Localize.T("Discord 起動待ち")?Localize.T("デスクトップ版 Discord を起動してサインインすると、自動的に接続を再試行します。"):state==Localize.T("認証中")?Localize.T("Discord の画面を確認してください。認証が完了すると自動的に切り替わります。"):state==Localize.T("認証待ち")?Localize.T("ボタンを押して、Discord の認可画面で VoiceDock を許可してください。"):state==Localize.T("通話待機中")?Localize.T("Discord で通話に参加すると、この画面に参加者が表示されます。"):Localize.Diagnostic(raw);
            action.Visibility=state==Localize.T("認証待ち")||state==Localize.T("接続エラー")?Visibility.Visible:Visibility.Collapsed;
            if(raw!=lastNote){
                lastNote=raw;
                System.Windows.Automation.AutomationProperties.SetHelpText(this,raw);
                string[] alerts={"復元","保存でき","変更でき","再試行","できません","OBS の"};
                warning.Text=String.Join("　",raw.Split(new[]{" / "},StringSplitOptions.RemoveEmptyEntries).Where(s=>alerts.Any(s.Contains)).Select(Localize.Diagnostic));
                warning.Visibility=warning.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
            }
            if(page!=Localize.T("ミキサー"))return;
            var ids=new HashSet<string>(rows.Select(v=>v.Id));
            foreach(string id in strips.Keys.Where(k=>!ids.Contains(k)).ToArray()){cards.Children.Remove(strips[id]);strips.Remove(id);}
            foreach(var v in rows){ParticipantControl strip;if(!strips.TryGetValue(v.Id,out strip)){strip=new ParticipantControl(studio,v,OpenMicSettings);strips.Add(v.Id,strip);if(v.Local)cards.Children.Insert(0,strip);else cards.Children.Add(strip);}else strip.Refresh(v);}
        }
    }
}
