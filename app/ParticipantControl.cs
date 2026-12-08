using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace VoiceDock
{
    internal sealed class EstimateMeter : FrameworkElement
    {
        public static readonly DependencyProperty LevelProperty=DependencyProperty.Register("Level",typeof(double),typeof(EstimateMeter),
            new FrameworkPropertyMetadata(0.0,FrameworkPropertyMetadataOptions.AffectsRender));
        static readonly Brush On=Ui.B("#4C927C"),Off=Ui.B("#DEE6DE");
        double last=-1;
        public void Update(double db){
            double v=Double.IsNaN(db)?0:Math.Max(0,Math.Min(1,(db+60)/60));
            if(v==last)return;last=v;BeginAnimation(LevelProperty,new DoubleAnimation(v,TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation?180:0)));
        }
        protected override void OnRender(DrawingContext dc){
            double width=ActualWidth/20;
            for(int i=0;i<20;i++)dc.DrawRoundedRectangle(i<Math.Round(20*(double)GetValue(LevelProperty))?On:Off,null,
                new Rect(i*width,2,Math.Max(1,width-2),5),1,1);
        }
    }
    internal sealed class ParticipantControl : Border
    {
        readonly Studio studio;
        readonly string id;
        readonly ContentControl portrait=new ContentControl();
        readonly TextBlock name=Ui.Text("",16,Ui.Ink,true), speech=Ui.Text("",11),level=Ui.Text("",12,Ui.Muted), amount=Ui.Text("",12,Ui.Ink,true),
            applied=Ui.Text("",14,Ui.Ink,true), correction=Ui.Text("",11,Ui.Muted), moreText=Ui.Text("",12,Ui.Muted);
        readonly Slider manual=new Slider{TickFrequency=1,SmallChange=1,LargeChange=5};
        readonly CheckBox auto=new CheckBox{Content=Localize.T("自動補正")};
        readonly Button mute,more;
        readonly EstimateMeter meter=new EstimateMeter{Width=76,Height=10,VerticalAlignment=VerticalAlignment.Center};
        readonly StackPanel detail=new StackPanel();
        readonly Grid controls;
        readonly Slider target=new Slider{Minimum=-40,Maximum=-8,TickFrequency=1,SmallChange=1,Width=120};
        readonly TextBlock targetValue=Ui.Text("",12);
        readonly System.Windows.Threading.DispatcherTimer settle=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(180)};
        bool sync,hasValue,manualPending,targetPending; ChannelView current;string avatarUrl,display;
        public ParticipantControl(Studio studio,ChannelView v){
            this.studio=studio;id=v.Id;Background=Ui.B(Ui.Paper);CornerRadius=new CornerRadius(10);BorderThickness=new Thickness(1);
            BorderBrush=Ui.B(Ui.Line);Padding=new Thickness(16,11,16,10);Margin=new Thickness(0,0,0,8);
            var head=Ui.Columns(0,-1,0,0,0);Ui.At(head,portrait.Margin(0,0,12),0);
            Ui.At(head,Ui.Col(name,speech.Margin(0,2,0,0)),1);
            Ui.At(head,auto.Margin(0,0,16),2);Ui.Name(auto,Localize.T("自動補正 ")+v.Name);
            mute=Ui.Button(Localize.T("ミュート"),delegate{if(current!=null){var c=current.Settings.Copy();c.Mute=false;c.LiveMute=!current.DiscordMuted;Save(c);}});
            mute.Width=82;mute.ToolTip=Localize.T("クリックしてミュート状態を切り替え");Ui.At(head,mute.Margin(0,0,8),3);
            more=Ui.Button(Localize.T("詳細"),delegate{detail.Visibility=detail.IsVisible?Visibility.Collapsed:Visibility.Visible;});more.Content=Ui.Icon(0xE712);more.Width=36;more.Padding=new Thickness(4);more.ToolTip=Localize.T("参加者の詳細設定");Ui.At(head,more,4);
            controls=Ui.Columns(-1,30,-1,28,122);
            var estimate=Ui.Col(Ui.Text(Localize.T("推定発話レベル"),11,Ui.Muted),Ui.Row(meter.Margin(0,0,8),level));
            Ui.At(controls,estimate,0);var trim=Ui.Columns(-1,0);Ui.At(trim,manual,0);Ui.At(trim,amount.Margin(6),1);
            Ui.At(controls,Ui.Col(Ui.Text(Localize.T("手動調整"),11,Ui.Muted),trim),2);
            Ui.At(controls,Ui.Col(Ui.Text(Localize.T("適用音量"),11,Ui.Muted),Ui.Row(applied,correction.Margin(6))),4);
            Ui.Name(manual,v.Name+Localize.T(" の手動調整"));Ui.Name(target,v.Name+Localize.T(" の目標レベル"));
            detail.Children.Add(moreText.Margin(0,0,0,5));
            var resume=Ui.Button(Localize.T("管理を再開"),delegate{studio.ResumeUser(id);});
            var follow=Ui.Button(Localize.T("ミュートを Discord に従わせる"),delegate{var c=current.Settings.Copy();c.Mute=false;c.LiveMute=null;Save(c);});
            detail.Children.Add(Ui.Row(Ui.Text(Localize.T("目標"),12),target.Margin(8),targetValue.Margin(5,0,12),resume,follow.Margin(7)));
            detail.Visibility=Visibility.Collapsed;detail.Margin=new Thickness(0,10,0,0);
            Child=Ui.Col(head,controls.Margin(0,8,0,0),detail);
            settle.Tick+=delegate{
                if(!manual.IsMouseCaptureWithin && !target.IsMouseCaptureWithin)CommitSliders();
            };
            manual.ValueChanged+=delegate{
                if(sync||current==null)return;
                manualPending=true;amount.Text=FormatManual(current.Settings.Auto,manual.Value);QueueCommit();
            };
            target.ValueChanged+=delegate{
                if(sync||current==null)return;
                targetPending=true;targetValue.Text=target.Value.ToString("0")+" dBFS";QueueCommit();
            };
            Unloaded+=delegate{CommitSliders();};
            auto.Click+=delegate{if(sync||current==null)return;CommitSliders();var c=current.Settings.Copy();c.Auto=auto.IsChecked==true;if(!c.Auto)c.ManualVolume=-1;Save(c);};
            Refresh(v);
        }
        static string FormatManual(bool autoMode,double value){
            return autoMode?value.ToString("+0;-0;0")+" dB":value<0?Localize.T("元の設定"):value.ToString("0")+" %";
        }
        void QueueCommit(){settle.Stop();settle.Start();}
        void CommitSliders(){
            settle.Stop();if(current==null||(!manualPending&&!targetPending))return;
            var c=current.Settings.Copy();
            if(manualPending){if(c.Auto)c.ManualDb=manual.Value;else c.ManualVolume=(int)manual.Value;}
            if(targetPending)c.TargetDb=target.Value;
            manualPending=targetPending=false;Save(c);
        }
        void Save(ChannelSettings c){studio.SetSettings(id,c);current.Settings=c;}
        public void Refresh(ChannelView v){
            current=v;sync=true;
            try{
                if(display!=v.Name||avatarUrl!=v.Avatar||!hasValue){
                    display=v.Name;avatarUrl=v.Avatar;portrait.Content=Ui.Portrait(display,avatarUrl,36,id.GetHashCode());name.Text=display;
                }
                hasValue=true;speech.Text=v.Local?Localize.T("自分のマイク"):v.DiscordMuted?Localize.T("ミュート"):v.Speaking?Localize.T("●  発話中"):Localize.T("○  待機");speech.Foreground=Ui.B(v.Speaking?Ui.Green:Ui.Muted);
                controls.Visibility=auto.Visibility=mute.Visibility=more.Visibility=v.Local?Visibility.Collapsed:Visibility.Visible;
                if(v.Local){detail.Visibility=Visibility.Collapsed;return;}
                auto.IsChecked=v.Settings.Auto;mute.Content=v.DiscordMuted?Localize.T("解除"):Localize.T("ミュート");mute.Background=Ui.B(v.DiscordMuted?"#F9DFD3":Ui.Paper);
                bool agc=v.Settings.Auto;
                if(!manualPending && !manual.IsMouseCaptureWithin){manual.Minimum=agc?-60:-1;manual.Maximum=agc?24:200;manual.Value=agc?v.Settings.ManualDb:v.Settings.ManualVolume;}
                amount.Text=FormatManual(agc,manual.Value);manual.ToolTip=agc?Localize.T("自動補正の目標からの好みの差"):Localize.T("Discord 音量。左端で元の設定に復元");
                applied.Text=v.AppliedVolume<0?"—":v.AppliedVolume+" %";
                correction.Text=agc?v.CorrectionPoints.ToString("+0;-0;±0")+" pt":Localize.T("手動");
                correction.ToolTip=Localize.T("自動補正によるスライダーの変化量");level.Text=Double.IsNaN(v.EstimatedDb)?Localize.T("未測定"):v.EstimatedDb.ToString("0.0")+" dBFS";
                meter.Update(v.EstimatedDb);level.ToolTip=Localize.Diagnostic(v.Measurement);
                moreText.Text=Localize.Diagnostic(v.Measurement)+Localize.T("    最終測定 ")+(v.LastMeasurement??"—")+Localize.T("    信頼度 ")+v.Confidence.ToString("P0");
                if(!targetPending)target.Value=v.Settings.TargetDb;targetValue.Text=target.Value.ToString("0")+" dBFS";
            }finally{sync=false;}
        }
    }
}
