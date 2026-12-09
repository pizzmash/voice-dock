using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace VoiceDock
{
    internal sealed class OverlayEditor : StackPanel
    {
        readonly Studio studio;
        readonly Dictionary<string,string> values=new Dictionary<string,string>{
            {"layout","column"},{"size","56"},{"font","20"},{"gap","12"},{"color","#59DFAD"},
            {"opacity","0.5"},{"hideSilent","0"},{"names","1"},{"hide",""},{"order",""},{"animation","pulse"}};
        readonly StackPanel stage=new StackPanel();
        readonly TextBlock previewMode=Ui.Text("",11,"#BFD1C9"), copied=Ui.Text("",11,Ui.Green);
        readonly TextBlock address=Ui.Text("",13,Ui.Muted);
        readonly Button copy,launch;
        readonly StackPanel controls=new StackPanel();
        readonly Border preview;
        string lastPeople; ChannelView[] roster=new ChannelView[0];
        readonly string keyPath;
        internal OverlayEditor(Studio studio,string keyPath){
            this.keyPath=keyPath;
            this.studio=studio;Load();
            var title=Ui.Columns(-1,0);Ui.At(title,Ui.Text(Localize.T("プレビュー"),14,"#F3F7F2",true),0);Ui.At(title,previewMode,1);
            var sample=new ScrollViewer{Content=stage,MaxHeight=260,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto};
            preview=Ui.Box(Ui.Col(title,sample.Margin(0,14,0,0)),Ui.Dark,18,10,false);Children.Add(preview);
            copy=Ui.Button(Localize.T("URL をコピー"),delegate{if(studio.ObsUrl.Length!=0){try{Clipboard.SetText(studio.ObsUrl+"/overlay");copied.Text=Localize.T("コピーしました");}catch(System.Runtime.InteropServices.ExternalException){copied.Text=Localize.T("もう一度コピーしてください");}}},0xE8C8,true);
            launch=Ui.Button(Localize.T("ブラウザーで確認"),delegate{if(address.Text.Length>0)System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(studio.ObsUrl+"/overlay"){UseShellExecute=true});});
            address.ToolTip=Localize.T("「URL をコピー」で OBS に貼り付ける完全な URL を取得します。");
            var urls=Ui.Columns(-1,0,0);Ui.At(urls,Ui.Box(address,Ui.Canvas,8,5),0);Ui.At(urls,copy.Margin(8),1);Ui.At(urls,launch.Margin(8),2);Ui.Name(address,Localize.T("オーバーレイ URL"));
            var hint=Ui.Wrapped(Localize.T("OBS に表示されない場合は、OBS でブラウザソースを選び「再読み込み」を押してください。"));
            Children.Add(Ui.Box(Ui.Col(Ui.Row(Ui.Text(Localize.T("ブラウザソース URL"),13,Ui.Ink,true),copied.Margin(10)),urls.Margin(0,7),hint.Margin(0,7)),Ui.Paper,14).Margin(0,10));
            var top=Ui.Columns(-1,-1);
            var vertical=Ui.Button(Localize.T("縦並び"),delegate{Set("layout","column");});var horizontal=Ui.Button(Localize.T("横並び"),delegate{Set("layout","row");});
            vertical.BorderThickness=horizontal.BorderThickness=new Thickness(0);
            Action mark=delegate{
                bool column=values["layout"]=="column";
                vertical.Background=Ui.B(column?Ui.Rail:Ui.Paper);
                horizontal.Background=Ui.B(column?Ui.Paper:Ui.Rail);
                vertical.Foreground=Ui.B(column?Ui.Ink:Ui.Muted);
                horizontal.Foreground=Ui.B(column?Ui.Muted:Ui.Ink);
            };
            vertical.Click+=delegate{mark();};horizontal.Click+=delegate{mark();};mark();
            Ui.At(top,Ui.Col(Ui.Text(Localize.T("レイアウト"),12,Ui.Muted),Ui.Row(vertical,horizontal.Margin(5)).Margin(0,5)),0);
            var colors=Ui.Row();var custom=new TextBox{Text=values["color"],Width=104};Ui.Name(custom,Localize.T("強調色の16進表記"));
            foreach(string hex in new[]{"#59DFAD","#FF9A71","#8DBDFF","#E5A3D0"}){
                var sw=Ui.Button(hex,delegate{custom.Text=hex;Set("color",hex);});sw.Width=26;sw.Height=26;sw.Padding=new Thickness(0);
                sw.Content="";sw.Background=Ui.B(hex);sw.ToolTip=hex;colors.Children.Add(sw.Margin(0,0,4));}
            custom.TextChanged+=delegate{if(System.Text.RegularExpressions.Regex.IsMatch(custom.Text,"^#[0-9a-fA-F]{6}$"))Set("color",custom.Text);};
            colors.Children.Add(custom);Ui.At(top,Ui.Col(Ui.Text(Localize.T("発話時の強調色"),12,Ui.Muted),colors.Margin(0,5)),1);
            controls.Children.Add(top);var sizes=Ui.Columns(-1,-1);
            Ui.At(sizes,Ui.Col(Range(Localize.T("アイコンサイズ"),"size",16,160," px"),Range(Localize.T("文字サイズ"),"font",8,72," px")),0);
            Ui.At(sizes,Ui.Col(Range(Localize.T("間隔"),"gap",0,100," px"),Range(Localize.T("非発話時の不透明度"),"opacity",0,100," %")).Margin(22),1);
            controls.Children.Add(sizes.Margin(0,12));controls.Children.Add(Ui.Row(Check(Localize.T("表示名"),"names","1","0"),
                Check(Localize.T("発話中のみ"),"hideSilent","1","0"),Check(Localize.T("発話アニメーション"),"animation","pulse","none")).Margin(0,10));
            var filters=new Expander{Header=Ui.Text(Localize.T("表示順・非表示のユーザー")),Margin=new Thickness(0,14,0,0)};
            var fields=Ui.Columns(-1,12,-1).Margin(0,8);Ui.At(fields,Field(Localize.T("表示順の ID（カンマ区切り）"),"order"),0);Ui.At(fields,Field(Localize.T("非表示の ID"),"hide"),2);
            filters.Content=fields;controls.Children.Add(filters);
            Children.Add(Ui.Wrapped(Localize.T("音声は OBS の「デスクトップ音声」で PC 全体を、「アプリケーション音声キャプチャ」で Discord のみを取り込めます。")).Margin(2,8));Children.Add(Ui.Box(controls).Margin(0,10));
            Push();Refresh(new ChannelView[0]);
        }
        FrameworkElement Field(string label,string key){var box=new TextBox{Text=values[key],MaxLength=1600};Ui.Name(box,label);
            box.TextChanged+=delegate{Set(key,box.Text);};return Ui.Col(Ui.Text(label,11,Ui.Muted),box);}
        UIElement Check(string label,string key,string yes,string no){var c=new CheckBox{Content=label,IsChecked=values[key]==yes};
            c.Click+=delegate{Set(key,c.IsChecked==true?yes:no);};return c.Margin(0,0,15);}
        UIElement Range(string label,string key,int min,int max,string unit){
            double n=N(key);if(key=="opacity")n*=100;
            var value=Ui.Text("",12,Ui.Green,true);var slider=new Slider{Minimum=min,Maximum=max,Value=n,TickFrequency=1};Ui.Name(slider,label);
            var head=Ui.Columns(-1,0);Ui.At(head,Ui.Text(label,12,Ui.Muted),0);Ui.At(head,value,1);
            value.Text=slider.Value.ToString("0")+unit;
            slider.ValueChanged+=delegate{value.Text=slider.Value.ToString("0")+unit;Set(key,(slider.Value/(key=="opacity"?100:1)).ToString(CultureInfo.InvariantCulture));};
            return Ui.Col(head,slider).Margin(0,5);
        }
        double N(string key){return Double.Parse(values[key],CultureInfo.InvariantCulture);}
        void Load(){
            try{using(var r=Registry.CurrentUser.OpenSubKey(keyPath)){if(r==null)return;
                var pairs=new[]{"size:Size:16:160","font:Font:8:72","gap:Gap:0:100","opacity:Opacity:0:100"};
                foreach(var pair in pairs){var a=pair.Split(':');int n;if(Int32.TryParse(Convert.ToString(r.GetValue(a[1])),out n)){
                    n=Math.Min(Int32.Parse(a[3]),Math.Max(Int32.Parse(a[2]),n));values[a[0]]=(n/(a[0]=="opacity"?100.0:1)).ToString(CultureInfo.InvariantCulture);}}
                values["layout"]=Convert.ToString(r.GetValue("Row","0"))=="1"?"row":"column";values["animation"]=Convert.ToString(r.GetValue("Static","0"))=="1"?"none":"pulse";
                values["names"]=Convert.ToString(r.GetValue("Names","1"));values["hideSilent"]=Convert.ToString(r.GetValue("HideSilent","0"));
                values["hide"]=Convert.ToString(r.GetValue("Hide",""));values["order"]=Convert.ToString(r.GetValue("Order",""));
                int col;if(Int32.TryParse(Convert.ToString(r.GetValue("Color")),out col))values["color"]="#"+(col&0xffffff).ToString("X6");}}
            catch(System.Security.SecurityException){copied.Text=Localize.T("保存済み設定を読めません");}
        }
        void Set(string key,string value){
            values[key]=value;
            try{using(var r=Registry.CurrentUser.CreateSubKey(keyPath)){
                string[] keys={"layout","animation","names","hideSilent","size","font","gap","opacity","color","order","hide"};
                string[] names={"Row","Static","Names","HideSilent","Size","Font","Gap","Opacity","Color","Order","Hide"};
                object val=value;
                if(key=="layout")val=value=="row"?1:0;else if(key=="animation")val=value=="none"?1:0;
                else if(key=="opacity")val=(int)Math.Round(N(key)*100);else if(key=="color")val=Convert.ToInt32(value.Substring(1),16);
                r.SetValue(names[Array.IndexOf(keys,key)],val);
            }}catch(System.Security.SecurityException){copied.Text=Localize.T("表示設定を保存できません");}
            Push();lastPeople=null;Refresh(roster);
        }
        void Push(){studio.OverlayOptions(String.Join("&",values.Select(kv=>kv.Key+"="+Uri.EscapeDataString(kv.Value))));}
        public void Refresh(ChannelView[] people){
            roster=people;string url=String.IsNullOrEmpty(studio.ObsUrl)?"":new Uri(studio.ObsUrl).GetLeftPart(UriPartial.Authority)+"/…/overlay";if(address.Text!=url)address.Text=url;copy.IsEnabled=launch.IsEnabled=url.Length>0;
            bool sample=people.Length==0;previewMode.Text=sample?Localize.T("サンプル表示"):Localize.T("現在の参加者");
            var rows=sample?new[]{new ChannelView{Id="sample-1",Name="Alpha",Speaking=true},new ChannelView{Id="sample-2",Name="Bravo"}}:people;
            string signature=String.Join("\n",rows.Select(v=>v.Id+" "+v.Name+" "+v.Avatar+" "+v.Speaking));
            if(signature==lastPeople)return;lastPeople=signature;stage.Children.Clear();
            bool row=values["layout"]=="row";stage.Orientation=row?Orientation.Horizontal:Orientation.Vertical;
            var order=values["order"].Split(',').Select(v=>v.Trim()).ToList();var hidden=values["hide"].Split(',').Select(v=>v.Trim()).ToList();
            foreach(var v in rows.Where(x=>!hidden.Contains(x.Id)&&(values["hideSilent"]!="1"||x.Speaking)).OrderBy(x=>order.Contains(x.Id)?order.IndexOf(x.Id):Int32.MaxValue)){
                double size=N("size");var portrait=Ui.Portrait(v.Name,v.Avatar,Math.Max(10,size-6),v.Id.GetHashCode());
                var ring=new Border{CornerRadius=new CornerRadius(size),BorderThickness=new Thickness(3),BorderBrush=v.Speaking?Ui.B(values["color"]):Brushes.Transparent,Child=portrait};
                if(v.Speaking && values["animation"]=="pulse" && SystemParameters.ClientAreaAnimation)
                    ring.BeginAnimation(OpacityProperty,new DoubleAnimation(.72,1,TimeSpan.FromMilliseconds(630)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever});
                var tile=Ui.Row(ring);if(values["names"]!="0")tile.Children.Add(Ui.Text(v.Name,N("font"),"#FAFFFA",true).Margin(8));
                tile.Opacity=v.Speaking?1:N("opacity");tile.Margin=new Thickness(0,0,row?N("gap"):0,row?0:N("gap"));stage.Children.Add(tile);
            }
        }
    }
}
