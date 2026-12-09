using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace VoiceDock
{
    internal static class DesignSmoke
    {
        static IEnumerable<T> Children<T>(DependencyObject parent) where T:DependencyObject{
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){
                var c=VisualTreeHelper.GetChild(parent,i);if(c is T)yield return (T)c;
                foreach(var d in Children<T>(c))yield return d;
            }
        }
        static void Pump(int ms){var until=Stopwatch.StartNew();while(until.ElapsedMilliseconds<ms){
            var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));Dispatcher.PushFrame(frame);Thread.Sleep(12);
        }}
        static void Save(DockWindow w,string path){var root=(FrameworkElement)w.Content;root.UpdateLayout();
            var target=new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth),(int)Math.Ceiling(root.ActualHeight),96,96,PixelFormats.Pbgra32);target.Render(root);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(target));using(var f=File.Create(path))png.Save(f);
        }
        public static void Run(string data,string art){
            var states=new Dictionary<string,string>{{"Discord 接続待機中 • Discord の起動を待っています","Discord 起動待ち"},
                {"認証するには「Discord と連携」を押してください","認証待ち"},{"Discord で VoiceDock を認証してください","認証中"},
                {"Discord 接続済み • 通話待機中","通話待機中"},{"Discord 接続済み • 通話中","通話中"},
                {"Discord が応答しません。再接続しています","再接続中"},{"Discord 接続エラー","接続エラー"}};
            foreach(var pair in states)if(DockWindow.ConnectionState(pair.Key,false)!=pair.Value)throw new Exception("Connection state failed");
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};Program.LoadTheme(app);
            using(var studio=new Studio(data,true,null,null,0)){
                string key=@"Software\VoiceDock\Test-"+Guid.NewGuid().ToString("N");
                var w=new DockWindow(studio,key){Top=-16000,Left=-16000,WindowStartupLocation=WindowStartupLocation.Manual,ShowInTaskbar=false,ShowActivated=false,Width=1150,Height=805};
                w.Show();try{
                    Pump(18500);w.Update();Pump(260);
                    var labels=Children<TextBlock>(w).Where(t=>t.IsVisible).ToList();
                    if(!labels.Any(t=>t.Text=="Alpha") || !labels.Any(t=>t.Text=="Demo User"))throw new Exception("Demo roster missing");
                    if(art!=null){Save(w,Path.Combine(art,"mixer.png"));}
                    var auto=Children<Button>(w).First(b=>b.IsVisible&&System.Windows.Automation.AutomationProperties.GetName(b)==Localize.T("自動補正")+" Alpha");
                    auto.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Pump(220);if(studio.Snapshot()[0].Settings.Auto)throw new Exception("Automatic correction toggle failed");
                    var trim=Children<Slider>(w).First(control=>control.IsVisible && System.Windows.Automation.AutomationProperties.GetName(control).IndexOf(Localize.T("手動調整"),StringComparison.OrdinalIgnoreCase)>=0);
                    trim.Value=132;Pump(500);
                    if(studio.Snapshot()[0].Settings.ManualVolume!=132)throw new Exception("Manual slider did not commit");
                    foreach(int delta in new[]{60,60,120,-120}){
                        var wheel=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,delta){RoutedEvent=Mouse.PreviewMouseWheelEvent};
                        trim.RaiseEvent(wheel);
                        if(!wheel.Handled)throw new Exception("Manual volume wheel was not consumed");
                    }
                    Pump(500);
                    if(studio.Snapshot()[0].Settings.ManualVolume!=133)throw new Exception("Wheel adjustment did not commit");
                    w.Navigate(Localize.T("OBS オーバーレイ"));Pump(450);
                    var filters=Children<Expander>(w).Single(e=>e.IsVisible);
                    filters.IsExpanded=true;filters.BringIntoView();Pump(120);
                    var fields=Children<TextBox>(filters).ToArray();
                    if(fields.Length!=2 || Math.Abs(fields[0].TranslatePoint(new Point(),filters).Y-fields[1].TranslatePoint(new Point(),filters).Y)>0.5
                        || Math.Abs(fields[0].ActualHeight-fields[1].ActualHeight)>0.5 || Math.Abs(fields[0].ActualWidth-fields[1].ActualWidth)>1.0)
                        throw new Exception("Overlay filter fields must align: "+String.Join(", ",fields.Select(f=>f.TranslatePoint(new Point(),filters).Y+"/"+f.ActualWidth+"x"+f.ActualHeight)));
                    // Capture the compact horizontal preview together with the expanded filters.
                    var horizontal=Children<Button>(w).First(b=>b.IsVisible&&System.Windows.Automation.AutomationProperties.GetName(b)==Localize.T("横並び"));
                    horizontal.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(180);
                    using(var prefs=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key)){
                        if(prefs==null || Convert.ToInt32(prefs.GetValue("Row"))!=1)throw new Exception("Overlay layout not saved");
                    }
                    var preview=Children<StackPanel>(w).FirstOrDefault(p=>p.IsVisible&&p.Orientation==Orientation.Horizontal&&p.Children.Count==3&&Children<TextBlock>(p).Any(t=>t.Text=="Alpha")&&Children<TextBlock>(p).Any(t=>t.Text=="Bravo"));
                    if(preview==null)throw new Exception("Overlay preview did not switch to horizontal layout");
                    if(art!=null){preview.BringIntoView();Pump(120);Save(w,Path.Combine(art,"overlay.png"));}
                    w.Navigate(Localize.T("設定"));Pump(120);
                    Func<string,Button> findButton=label=>Children<Button>(w).Single(b=>b.IsVisible && Equals(b.Content,Localize.T(label)));
                    var saveDefaults=findButton("保存");
                    var resetDefaults=findButton("初期設定にリセット");
                    var target=Children<Slider>(w).Single(s=>s.IsVisible && s.Minimum==-40);
                    var toggle=Children<CheckBox>(w).Single(s=>Equals(s.Content,Localize.T("自動音量補正を有効にする")));
                    if(saveDefaults.IsEnabled)throw new Exception("Initial save enabled");
                    target.Value=-28;
                    if(!saveDefaults.IsEnabled)throw new Exception("Target edit not detected");
                    target.Value=-22;
                    if(saveDefaults.IsEnabled)throw new Exception("Reverted edit still dirty");
                    toggle.IsChecked=false;
                    if(!saveDefaults.IsEnabled)throw new Exception("Toggle edit not detected");
                    target.Value=-28;
                    saveDefaults.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(saveDefaults.IsEnabled || studio.Defaults.TargetDb!=-28)throw new Exception("Save failed");
                    target.Value=-30;
                    foreach(bool accept in new[]{false,true}){
                        w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate{
                            var dialog=w.OwnedWindows.Cast<Window>().Single();
                            var button=Children<Button>(dialog).Single(b=>Equals(b.Content,Localize.T(accept?"リセットして保存":"キャンセル")));
                            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        }));
                        resetDefaults.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        var persisted=new SettingsFile(data).Data.Defaults;
                        if(target.Value!=(accept?-22:-30) || saveDefaults.IsEnabled==accept ||
                           persisted.TargetDb!=(accept?-22:-28) || persisted.Auto!=accept)
                            throw new Exception("Reset dialog failed: "+accept);
                    }
                    var pwd=Children<PasswordBox>(w).Single(p=>p.IsVisible);
                    var port=Children<TextBox>(w).First(p=>p.IsVisible && p.Text=="4455");
                    if(pwd.Background.ToString()!=port.Background.ToString() || pwd.Foreground.ToString()!=port.Foreground.ToString())
                        throw new Exception("Password field does not match the dark input theme");
                    if(art!=null){
                        w.Height=920;
                        Pump(120);
                        Save(w,Path.Combine(art,"settings.png"));
                    }
                    w.Height=650;Pump(120);
                    var scroll=Children<ScrollViewer>(w).First(v=>v.IsVisible && v.ScrollableHeight>0);
                    var bar=Children<ScrollBar>(scroll).First(b=>b.IsVisible && b.Orientation==Orientation.Vertical);
                    var handle=bar.Track.Thumb;
                    if(handle.Template.FindName("handle",handle)==null)throw new Exception("Settings scrollbar theme missing");
                    scroll.ScrollToEnd();Pump(120);
                    if(scroll.VerticalOffset<=0 || bar.Value!=scroll.VerticalOffset)throw new Exception("Settings scrollbar failed to scroll");
                    w.Navigate(Localize.T("アプリ情報"));Pump(120);
                    w.Close();if(w.IsVisible)throw new Exception("Window did not go to tray");
                    w.Restore();Pump(120);if(!w.IsVisible)throw new Exception("Window did not restore");
                    Console.WriteLine("PASS WPF mixer, edit, overlay preview, settings, tray hide/restore");
                }finally{w.ExitApp();Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(key,false);}
            }
            app.Shutdown();
        }
    }
}
