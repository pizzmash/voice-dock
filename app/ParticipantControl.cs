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
        static readonly Brush On=Ui.B("#B8BAC6"),Off=Ui.B("#41424B");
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
    internal sealed class VolumeGauge : FrameworkElement
    {
        double volume = -1;
        bool editable;
        public void Update(double value, bool manual){
            if(volume==value && editable==manual)return;
            volume=value;editable=manual;InvalidateVisual();
        }
        protected override void OnRender(DrawingContext dc){
            double width=Math.Max(0,ActualWidth-16), mid=8+width/2, y=33;
            dc.DrawRoundedRectangle(Ui.B("#45454E"),null,new Rect(8,y-1,width,3),2,2);
            dc.DrawRectangle(Ui.B("#777480"),null,new Rect(mid,y-8,1,16));
            if(volume<0)return;
            double x=8+width*Math.Max(0,Math.Min(200,volume))/200;
            dc.DrawRoundedRectangle(Ui.B("#B8ADD4"),null,new Rect(Math.Min(x,mid),y-2,Math.Abs(x-mid),5),2,2);
            if(editable)dc.DrawEllipse(Ui.B("#C4B4E4"),new Pen(Ui.B("#ECE7FA"),1.5),new Point(x,y),6,6);
            var text=new FormattedText(volume.ToString("0")+"%",System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,new Typeface("Segoe UI Semibold"),14,Ui.B(Ui.Ink),VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(text,new Point(Math.Max(0,Math.Min(ActualWidth-text.Width,x-text.Width/2)),6));
        }
    }

    internal sealed class ParticipantControl : Border
    {
        readonly Studio studio;
        readonly string id;
        ChannelView current;
        readonly Border ring=new Border{BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(22),Padding=new Thickness(2)};
        readonly TextBlock name=Ui.Text("",16,Ui.Ink,true),level=Ui.Text("",11,Ui.Muted);
        readonly EstimateMeter meter=new EstimateMeter{Width=116,Height=10,HorizontalAlignment=HorizontalAlignment.Left};
        readonly VolumeGauge gauge=new VolumeGauge{Height=48};
        readonly Slider manual=new Slider{Minimum=0,Maximum=200,TickFrequency=1,SmallChange=1,LargeChange=5,
            Height=26,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,20,0,0),Opacity=0};
        readonly Button mode,mute;
        readonly System.Windows.Threading.DispatcherTimer settle=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(180)};
        bool sync,pending;
        int wheelRemainder;
        string lastName,lastAvatar;
        public ParticipantControl(Studio studio,ChannelView v,Action micSettings){
            this.studio=studio;id=v.Id;
            BorderBrush=Ui.B(Ui.Line);BorderThickness=new Thickness(0,1,0,0);
            var row=Layout();row.MinHeight=89;Child=row;
            var identity=Ui.Row(ring,name.Margin(9));
            if(v.Local){var tag=Ui.Badge(Ui.Text(Localize.T("自分"),10),Ui.Rail);tag.VerticalAlignment=VerticalAlignment.Center;tag.Padding=new Thickness(5,1,5,1);identity.Children.Add(tag.Margin(5));}
            var info=Ui.Col(identity,meter.Margin(0,3),level);info.VerticalAlignment=VerticalAlignment.Center;
            Ui.At(row,info,0);
            var track=new Grid{VerticalAlignment=VerticalAlignment.Center};track.Children.Add(gauge);track.Children.Add(manual);
            Ui.Name(manual,v.Name+Localize.T(" の手動調整"));Ui.At(row,track,1);
            track.Visibility=v.Local?Visibility.Collapsed:Visibility.Visible;
            manual.IsKeyboardFocusWithinChanged+=delegate{track.Background=manual.IsKeyboardFocusWithin?Ui.B(Ui.Rail):null;};
            mode=Ui.Button("",delegate{
                if(current.Local){micSettings();return;}
                Commit();var c=current.Settings.Copy();c.Auto=!c.Auto;
                if(!c.Auto)c.ManualVolume=current.AppliedVolume;
                Save(c);Refresh(current);
            });
            mode.Width=82;mode.Height=28;mode.Padding=new Thickness(2);mode.FontSize=12;Ui.At(row,mode,3);
            mute=Ui.Button("",delegate{var c=current.Settings.Copy();c.Mute=false;c.LiveMute=!current.DiscordMuted;Save(c);});
            mute.Width=28;mute.Height=28;mute.Padding=new Thickness(0);mute.BorderThickness=new Thickness(0);mute.Background=Brushes.Transparent;
            mute.Visibility=v.Local?Visibility.Collapsed:Visibility.Visible;Ui.At(row,mute,5);
            track.PreviewMouseWheel+=delegate(object sender,System.Windows.Input.MouseWheelEventArgs e){
                if(manual.Visibility!=Visibility.Visible || current.Local)return;
                wheelRemainder+=e.Delta;
                int steps=wheelRemainder/System.Windows.Input.Mouse.MouseWheelDeltaForOneLine;
                wheelRemainder%=System.Windows.Input.Mouse.MouseWheelDeltaForOneLine;
                manual.Value=Math.Max(manual.Minimum,Math.Min(manual.Maximum,manual.Value+steps*manual.SmallChange));
                e.Handled=true;
            };
            manual.ValueChanged+=delegate{if(!sync){pending=true;gauge.Update(manual.Value,true);settle.Stop();settle.Start();}};
            settle.Tick+=delegate{if(!manual.IsMouseCaptureWithin)Commit();};
            Unloaded+=delegate{Commit();};
            if(!v.Local){
                ContextMenu=new ContextMenu();
                ContextMenuOpening+=delegate{PopulateMenu();};
                Focusable=true;
            }
            Refresh(v);
        }
        internal static Grid Layout(){return Ui.Columns(166,-1,18,82,7,28);}
        void Save(ChannelSettings c){studio.SetSettings(id,c);current.Settings=c;}
        void Commit(){
            settle.Stop();if(!pending)return;pending=false;
            var c=current.Settings.Copy();if(c.Auto)return;
            c.ManualVolume=(int)Math.Round(manual.Value);Save(c);
        }
        void PopulateMenu(){
            ContextMenu.Items.Clear();
            AddAdjustment(Localize.T("目標"),-40,-8,current.Settings.TargetDb,delegate(ChannelSettings c,double x){c.TargetDb=x;});
            if(current.Settings.Auto)AddAdjustment(Localize.T("手動ゲイン"),-60,24,current.Settings.ManualDb,delegate(ChannelSettings c,double x){c.ManualDb=x;});
            AddCommand(Localize.T("元の設定"),delegate{var c=current.Settings.Copy();c.Auto=false;c.ManualVolume=-1;Save(c);});
            AddCommand(Localize.T("管理を再開"),delegate{studio.ResumeUser(id);});
            AddCommand(Localize.T("ミュートを Discord に従わせる"),delegate{var c=current.Settings.Copy();c.Mute=false;c.LiveMute=null;Save(c);});
        }
        void AddCommand(string text,Action action){var item=new MenuItem{Header=text};item.Click+=delegate{action();};ContextMenu.Items.Add(item);}
        void AddAdjustment(string label,double min,double max,double value,Action<ChannelSettings,double> set){
            var slider=new Slider{Minimum=min,Maximum=max,Value=value,Width=130,TickFrequency=1};
            var amount=Ui.Text(value.ToString("0"),12,"#252530");
            slider.ValueChanged+=delegate{var c=current.Settings.Copy();set(c,slider.Value);Save(c);amount.Text=slider.Value.ToString("0");};
            Ui.Name(slider,label);ContextMenu.Items.Add(new MenuItem{StaysOpenOnClick=true,Header=Ui.Row(Ui.Text(label,12,"#252530"),slider.Margin(8),amount.Margin(6))});
        }
        public void Refresh(ChannelView v){
            current=v;
            if(lastName!=v.Name || lastAvatar!=v.Avatar){
                lastName=v.Name;lastAvatar=v.Avatar;ring.Child=Ui.Portrait(v.Name,v.Avatar,30,id.GetHashCode());name.Text=v.Name;
            }
            ring.BorderBrush=v.Speaking?Ui.B("#80CBAA"):Brushes.Transparent;
            System.Windows.Automation.AutomationProperties.SetHelpText(name,v.Speaking?Localize.T("発話中"):"");
            double db=v.EstimatedDb;
            string status=null;
            if(v.Local){
                if(studio.Demo)db=-58.7;
                else if(!studio.MicSettings.Enabled)status=Localize.T("自動補正オフ");
                else if(studio.PauseLearning)status=Localize.T("測定を一時停止中");
                else {db=studio.MicLevel;if(double.IsNaN(db))status=Localize.T(studio.MicStatus);}
            }
            if(!v.Local && Double.IsNaN(db) && !String.IsNullOrEmpty(v.Measurement))
                status=Localize.T(v.Measurement);
            level.ToolTip=status;
            meter.Visibility=status==null?Visibility.Visible:Visibility.Collapsed;
            meter.Update(db);level.Text=status??(Double.IsNaN(db)?Localize.T("未測定"):db.ToString("0.0")+" dBFS");
            bool agc=v.Local||v.Settings.Auto;
            string label=Localize.T(v.Local?"マイク設定":agc?"自動補正":"手動固定");
            mode.Content=label;Ui.Name(mode,label+" "+v.Name);mode.Background=Ui.B(agc?"#35333E":"#494253");
            if(v.Local)return;
            if(agc)wheelRemainder=0;
            manual.Visibility=agc?Visibility.Collapsed:Visibility.Visible;
            double volume=v.AppliedVolume;
            if(!agc){
                if(pending||manual.IsMouseCaptureWithin)volume=manual.Value;
                else{
                    if(v.Settings.ManualVolume>=0)volume=v.Settings.ManualVolume;
                    sync=true;manual.Value=volume<0?100:volume;sync=false;
                }
            }
            gauge.Update(volume,!agc);gauge.ToolTip=Localize.T("適用音量")+" "+(volume<0?"—":volume+"%");
            string muteName=Localize.T(v.DiscordMuted?"解除":"ミュート");Ui.Name(mute,muteName+" "+v.Name);
            mute.ToolTip=muteName;
            if(mute.Tag==null || (bool)mute.Tag!=v.DiscordMuted){
                mute.Tag=v.DiscordMuted;mute.Content=Ui.Icon(v.DiscordMuted?0xE74F:0xE767,15,v.DiscordMuted?"#F39A99":Ui.Muted);
            }
        }
    }
}
