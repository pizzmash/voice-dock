using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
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
        readonly Forms.NotifyIcon tray;
        readonly System.Drawing.Icon trayIcon;
        readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(130)};
        readonly StackPanel body=new StackPanel(), cards=new StackPanel(), nav=new StackPanel();
        readonly ScrollViewer scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        readonly Dictionary<string,Button> navigation=new Dictionary<string,Button>();
        readonly Dictionary<string,ParticipantControl> strips=new Dictionary<string,ParticipantControl>();
        readonly TextBlock title=Ui.Text("",31,Ui.Ink,true),subtitle=Ui.Text("",13,Ui.Muted),context=Ui.Text("",12,Ui.Muted),
            sessionState=Ui.Text("",12,"#ECF6EC",true),status=Ui.Text("",12,Ui.Green,true),notice=Ui.Text("",12,Ui.Muted),
            emptyTitle=Ui.Text("",19,Ui.Ink,true),emptyHint=Ui.Wrapped(""), warning=Ui.Wrapped(""), detailStatus=Ui.Wrapped("");
        readonly TextBlock[] counts={Ui.Text("0",27,"#F1F6EE",true),Ui.Text("0",27,"#F1F6EE",true),Ui.Text("0",27,"#F1F6EE",true)};
        readonly Button demo,action,pause;
        readonly Border empty,summary;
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
            var shell=Ui.Columns(205,-1);shell.Background=Ui.B(Ui.Canvas);Content=shell;
            var rail=new DockPanel{Background=Ui.B(Ui.Dark),LastChildFill=true};
            Ui.At(shell,rail,0);
            var brand=Ui.Row(new Image{Source=Icon,Width=35,Height=35},Ui.Text("VoiceDock",23,"#F1F5EB",true).Margin(9));
            var brandBox=brand.Margin(20,24,0,34);DockPanel.SetDock(brandBox,Dock.Top);rail.Children.Add(brandBox);
            var lower=new StackPanel{Margin=new Thickness(14,0,14,16)};
            lower.Children.Add(Ui.Text(Localize.T("Discord デスクトップ"),11,"#AFBFBA").Margin(9,0,0,5));lower.Children.Add(sessionState.Margin(9,0,0,12));
            demo=Ui.Button(Localize.T("デモを開始"),delegate{studio.SetDemo(!studio.Demo);Update();});demo.Background=Ui.B(Ui.Rail);demo.Foreground=Ui.B("#D8E8DF");demo.BorderBrush=Ui.B("#47625B");
            lower.Children.Add(demo);DockPanel.SetDock(lower,Dock.Bottom);rail.Children.Add(lower);
            nav.Margin=new Thickness(12,0,12,0);rail.Children.Add(nav);
            Nav(Localize.T("ミキサー"),0xE9E9);Nav(Localize.T("OBS オーバーレイ"),0xE7F4);
            nav.Children.Add(new Border{Height=1,Background=Ui.B("#354A48"),Margin=new Thickness(8,16,8,13)});
            Nav(Localize.T("設定"),0xE713);Nav(Localize.T("アプリ情報"),0xE946);
            var workspace=new DockPanel();Ui.At(shell,workspace,1);
            var bar=Ui.Columns(-1,0);Ui.At(bar,context,0);Ui.At(bar,Ui.Badge(status,Ui.Mint),1);
            var top=Ui.Box(bar,"#FCFDF9",0,0,false);top.BorderBrush=Ui.B(Ui.Line);top.BorderThickness=new Thickness(0,0,0,1);
            top.Padding=new Thickness(30,12,30,12);DockPanel.SetDock(top,Dock.Top);workspace.Children.Add(top);
            scroll.Content=body;body.Margin=new Thickness(30,20,30,20);workspace.Children.Add(scroll);
            var heading=Ui.Columns(-1,0);Ui.At(heading,Ui.Col(title,subtitle.Margin(1,3,0,0)),0);Ui.At(heading,headerAction,1);
            body.Children.Add(heading.Margin(0,0,0,20));
            pause=Ui.Button(Localize.T("測定を一時停止"),delegate{studio.PauseLearning=!studio.PauseLearning;Update();});
            pause.Content=Ui.Row(Ui.Icon(0xE769).Margin(0,0,7),pauseLabel);
            var stats=Ui.Columns(-1,-1,-1);string[] keys={Localize.T("参加者"),Localize.T("発話中"),Localize.T("自動補正")};
            for(int i=0;i<3;i++){
                var item=Ui.Col(Ui.Text(keys[i],12,"#B6CEC0"),Ui.Row(counts[i],Ui.Text(Localize.T("人"),12,"#C1D4C7").Margin(6,9,0,0)));
                Ui.At(stats,new Border{Child=item,Padding=new Thickness(i==0?0:20,0,0,0),BorderBrush=Ui.B("#456356"),BorderThickness=new Thickness(i==0?0:1,0,0,0)},i);
            }
            summary=Ui.Box(stats,"#294638",17,10,false);mixer.Children.Add(summary);warning.Foreground=Ui.B("#854428");mixer.Children.Add(warning.Margin(2,8,2,0));
            var stripTitle=Ui.Columns(-1,0);Ui.At(stripTitle,Ui.Text(Localize.T("参加者"),16,Ui.Ink,true),0);Ui.At(stripTitle,notice,1);
            mixer.Children.Add(stripTitle.Margin(0,16,0,10));mixer.Children.Add(cards);
            action=Ui.Button(Localize.T("Discord と連携"),delegate{studio.Authorize();},0xE71B,true);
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
        internal void Restore(){Show();if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;Activate();Update();}
        internal void ExitApp(){closing=true;Close();}
        void Nav(string name,int glyph){
            var button=Ui.Button(name,()=>Navigate(name));button.Content=Ui.Row(Ui.Icon(glyph,17,"#CDE0D3").Margin(0,0,12),Ui.Text(name,14,"#E4EBDF",true));
            button.HorizontalContentAlignment=HorizontalAlignment.Left;button.Padding=new Thickness(12,10,4,10);
            navigation.Add(name,button);nav.Children.Add(button.Margin(0,0,0,4));
        }
        internal void Navigate(string selected){
            page=selected;
            foreach(var entry in navigation){
                bool on=entry.Key==page;entry.Value.Background=Ui.B(on?"#355047":Ui.Dark);entry.Value.BorderBrush=Ui.B(on?"#506A5C":Ui.Dark);
            }
            mixer.Visibility=page==Localize.T("ミキサー")?Visibility.Visible:Visibility.Collapsed;
            overlay.Visibility=page==Localize.T("OBS オーバーレイ")?Visibility.Visible:Visibility.Collapsed;
            settings.Visibility=page==Localize.T("設定")?Visibility.Visible:Visibility.Collapsed;about.Visibility=page==Localize.T("アプリ情報")?Visibility.Visible:Visibility.Collapsed;
            title.Text=page==Localize.T("ミキサー")?Localize.T("通話ミキサー"):page;
            subtitle.Text=page==Localize.T("ミキサー")?Localize.T("参加者ごとの音量を調整します。"):page==Localize.T("OBS オーバーレイ")?Localize.T("配信に表示する参加者と発話時の見た目を設定します。"):
                page==Localize.T("設定")?Localize.T("新しい参加者の初期値と、アプリの起動方法を設定します。"):Localize.T("アプリのバージョンと接続の診断を確認できます。");
            context.Text=Localize.T("ワークスペース   /   ")+selected;headerAction.Content=page==Localize.T("ミキサー")?pause:null;
            scroll.ScrollToTop();Update();
        }
        void BuildSettings(){
            var c=studio.Defaults;
            var on=new CheckBox{Content=Localize.T("自動音量補正を有効にする"),IsChecked=c.Auto};
            var target=new Slider{Minimum=-40,Maximum=-8,Value=c.TargetDb,Width=180};Ui.Name(target,Localize.T("初期目標レベル"));
            var trim=new Slider{Minimum=-60,Maximum=24,Value=c.ManualDb,Width=180};Ui.Name(trim,Localize.T("初期手動調整"));
            var t=Ui.Text(c.TargetDb+" dBFS");var m=Ui.Text(c.ManualDb+" dB");
            target.ValueChanged+=delegate{t.Text=target.Value.ToString("0")+" dBFS";};trim.ValueChanged+=delegate{m.Text=trim.Value.ToString("+0;-0;0")+" dB";};
            var saved=Ui.Text("",12,Ui.Green);
            var save=Ui.Button(Localize.T("初期設定を保存"),delegate{var v=studio.Defaults;v.Auto=on.IsChecked==true;v.TargetDb=target.Value;v.ManualDb=trim.Value;studio.SetDefaults(v);saved.Text=Localize.T("保存しました");},0xE74E);
            settings.Children.Add(Ui.Box(Ui.Col(Ui.Text(Localize.T("参加者の初期設定"),17,Ui.Ink,true),on.Margin(0,14),
                Ui.Row(Ui.Text(Localize.T("目標レベル")),target.Margin(12),t).Margin(0,12),Ui.Row(Ui.Text(Localize.T("手動調整　")),trim.Margin(12),m),
                Ui.Row(save,saved.Margin(8)).Margin(0,10))));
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
        }
        void BuildMicSettings(){
            var previous = studio.MicSettings;
            var enable = new CheckBox { Content = Localize.T("配信マイクの自動調整"), IsChecked = previous.Enabled };
            var port = new TextBox { Text = previous.Port.ToString(), Width = 72 };
            var password = new PasswordBox { Width = 170 };
            try { password.Password = previous.Password(); } catch (System.Security.Cryptography.CryptographicException) { }
            catch (FormatException) { }
            var microphone = new TextBox { Text = previous.Microphone, Width = 200 };
            var discord = new TextBox { Text = previous.Discord, Width = 200 };
            var error = Ui.Wrapped("");
            var apply = Ui.Button(Localize.T("適用"), delegate {
                int number;
                Int32.TryParse(port.Text, out number);
                var config = new ObsMicSettings { Enabled = enable.IsChecked == true, Port = number,
                    Microphone = microphone.Text, Discord = discord.Text };
                if (config.Enabled && !config.Valid()) { error.Text = Localize.T("ポートと異なる2つの入力名を指定してください。"); return; }
                try { config.SetPassword(password.Password); }
                catch (System.Security.Cryptography.CryptographicException) { error.Text = Localize.T("パスワードを保存できませんでした。"); return; }
                studio.ConfigureMic(config);
                error.Text = "";
            });
            settings.Children.Add(Ui.Box(Ui.Col(enable,
                Ui.Wrapped(Localize.T("OBS の WebSocket サーバーを有効にし、音声ミキサーに表示される入力名を指定してください。")).Margin(0,8),
                Ui.Row(Ui.Text(Localize.T("ポート")),port.Margin(8),Ui.Text(Localize.T("パスワード")).Margin(12),password.Margin(8)).Margin(0,8),
                Ui.Row(Ui.Text(Localize.T("マイク入力")),microphone.Margin(8)).Margin(0,8),
                Ui.Row(Ui.Text(Localize.T("Discord 音声入力")),discord.Margin(8)).Margin(0,8),
                Ui.Row(apply,micStatus.Margin(8)).Margin(0,10),error)).Margin(0,12));
        }
        void BuildAbout(){
            about.Children.Add(Ui.Box(Ui.Col(Ui.Row(new Image{Source=Icon,Width=52,Height=52},Ui.Col(Ui.Text("VoiceDock",24,Ui.Ink,true),Ui.Text("Version 0.3.0   ·   Windows x64",12,Ui.Muted)).Margin(14)),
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
        internal void Update(){
            micStatus.Text = Localize.T(studio.MicStatus);
            var rows=studio.Snapshot();string raw=studio.SourceStatus;bool demoMode=studio.Demo;
            string state=Localize.Diagnostic(ConnectionState(raw.Split(new[]{" / "},StringSplitOptions.None)[0],demoMode));
            demo.Content=demoMode?Localize.T("デモを終了"):Localize.T("デモを開始");Ui.Name(demo,demo.Content.ToString());
            status.Text=state;sessionState.Text="●  "+state;detailStatus.Text=Localize.Diagnostic(raw);status.ToolTip=Localize.Diagnostic(raw);
            pauseLabel.Text=studio.PauseLearning?Localize.T("測定を再開"):Localize.T("測定を一時停止");Ui.Name(pause,pauseLabel.Text);
            pause.IsEnabled=rows.Any(r=>!r.Local);
            int speaking=rows.Count(r=>r.Speaking&&!r.Local);
            counts[0].Text=rows.Length.ToString();counts[1].Text=rows.Count(r=>r.Speaking).ToString();counts[2].Text=rows.Count(r=>!r.Local&&r.Settings.Auto).ToString();
            empty.Visibility=rows.Length==0?Visibility.Visible:Visibility.Collapsed;
            emptyTitle.Text=state==Localize.T("認証待ち")?Localize.T("Discord と連携しましょう"):state==Localize.T("Discord 起動待ち")?Localize.T("Discord を起動してください"):state==Localize.T("通話待機中")?Localize.T("通話への参加を待っています"):state==Localize.T("通話中")?Localize.T("通話相手を待っています"):state;
            emptyHint.Text=state==Localize.T("Discord 起動待ち")?Localize.T("デスクトップ版 Discord を起動してサインインすると、自動的に接続を再試行します。"):state==Localize.T("認証中")?Localize.T("Discord の画面を確認してください。認証が完了すると自動的に切り替わります。"):state==Localize.T("認証待ち")?Localize.T("ボタンを押して、Discord の認可画面で VoiceDock を許可してください。"):state==Localize.T("通話待機中")?Localize.T("Discord で通話に参加すると、この画面に参加者が表示されます。"):Localize.Diagnostic(raw);
            action.Visibility=state==Localize.T("認証待ち")||state==Localize.T("接続エラー")?Visibility.Visible:Visibility.Collapsed;
            var solo=rows.FirstOrDefault(r=>r.Speaking&&!r.Local);
            string measurement=solo==null?"":solo.Measurement??Localize.T("測定待ち");
            if(measurement=="単独発話 / 推定" && solo.Settings.Auto)measurement=Localize.T("自動補正中");
            notice.Text=studio.PauseLearning?Localize.T("測定を一時停止中"):speaking>1?Localize.T("同時発話のため測定を保留"):rows.Any(r=>r.Measurement!=null&&r.Measurement.Contains("共有"))?Localize.T("共有音声のため測定を保留"):speaking==1?Localize.Diagnostic(measurement):rows.Length==0?"":Localize.T("発話待ち");
            if(raw!=lastNote){
                lastNote=raw;notice.ToolTip=Localize.Diagnostic(raw);
                System.Windows.Automation.AutomationProperties.SetHelpText(this,raw);
                string[] alerts={"復元","保存でき","変更でき","再試行","できません","OBS の"};
                warning.Text=String.Join("　",raw.Split(new[]{" / "},StringSplitOptions.RemoveEmptyEntries).Where(s=>alerts.Any(s.Contains)).Select(Localize.Diagnostic));
                warning.Visibility=warning.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
            }
            if(page==Localize.T("OBS オーバーレイ"))overlay.Refresh(rows);
            if(page!=Localize.T("ミキサー"))return;
            var ids=new HashSet<string>(rows.Select(v=>v.Id));
            foreach(string id in strips.Keys.Where(k=>!ids.Contains(k)).ToArray()){cards.Children.Remove(strips[id]);strips.Remove(id);}
            foreach(var v in rows){ParticipantControl strip;if(!strips.TryGetValue(v.Id,out strip)){strip=new ParticipantControl(studio,v);strips.Add(v.Id,strip);cards.Children.Add(strip);}else strip.Refresh(v);}
        }
    }
}
