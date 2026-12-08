using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VoiceDock
{
    internal static class Ui
    {
        internal const string Ink="#EDEDF1", Muted="#B6B6C2", Canvas="#1D1E23", Paper="#24252C", Line="#393A42",
            Green="#80CBAA", Mint="#393540", Dark="#14151A", Rail="#303138", Coral="#FF9A71";
        static readonly System.Collections.Generic.Dictionary<string,Brush> brushes=new System.Collections.Generic.Dictionary<string,Brush>();
        internal static Brush B(string value){
            Brush existing;if(brushes.TryGetValue(value,out existing))return existing;
            var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));b.Freeze();
            if(brushes.Count<128)brushes.Add(value,b);
            return b;
        }
        internal static TextBlock Text(string value,double size=13,string color=Ink,bool bold=false){
            return new TextBlock{Text=value,FontSize=size,Foreground=B(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
                VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        }
        internal static TextBlock Icon(int code,double size=15,string color=Ink){
            var t=Text(Char.ConvertFromUtf32(code),size,color);t.FontFamily=new FontFamily("Segoe MDL2 Assets");return t;
        }
        internal static StackPanel Row(params UIElement[] children){
            var p=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            foreach(var child in children)p.Children.Add(child);return p;
        }
        internal static StackPanel Col(params UIElement[] children){
            var p=new StackPanel();foreach(var child in children)p.Children.Add(child);return p;
        }
        internal static T Margin<T>(this T element,double l=0,double t=0,double r=0,double b=0) where T:FrameworkElement{
            element.Margin=new Thickness(l,t,r,b);return element;
        }
        internal static Border Box(UIElement child,string bg=Paper,double pad=14,double radius=10,bool line=true){
            return new Border{Child=child,Background=B(bg),Padding=new Thickness(pad),CornerRadius=new CornerRadius(radius),
                BorderThickness=new Thickness(line?1:0),BorderBrush=B(Line)};
        }
        internal static Button Button(string label,Action click,int glyph=0,bool primary=false){
            var b=new Button{Content=glyph==0?(object)label:Row(Icon(glyph,14,primary?"#FFFFFF":Ink).Margin(0,0,8),Text(label,13,primary?"#FFFFFF":Ink,true))};
            if(primary){b.Background=B("#5865F2");b.Foreground=B("#FFFFFF");b.BorderBrush=B(Green);}
            AutomationProperties.SetName(b,label);b.Click+=delegate{click();};return b;
        }
        internal static Grid Columns(params double[] widths){
            var g=new Grid();foreach(var w in widths)g.ColumnDefinitions.Add(new ColumnDefinition{Width=w==0?GridLength.Auto:
                (w<0?new GridLength(-w,GridUnitType.Star):new GridLength(w))});return g;
        }
        internal static void At(Grid g,UIElement child,int col){Grid.SetColumn(child,col);g.Children.Add(child);}
        internal static Border Badge(TextBlock text,string bg){var b=Box(text,bg,0,12,false);b.Padding=new Thickness(9,3,9,3);return b;}
        internal static BitmapSource Logo(){
            using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("VoiceDock.ico")){
                var d=new IconBitmapDecoder(s,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                var f=d.Frames[d.Frames.Count-1];f.Freeze();return f;
            }
        }
        internal static ImageSource Avatar(string url){
            if(String.IsNullOrEmpty(url))return null;
            try{
                var im=new BitmapImage();im.BeginInit();im.DecodePixelWidth=112;
                if(url.StartsWith("data:image/png;base64,",StringComparison.Ordinal) && url.Length<65536){
                    using(var ms=new MemoryStream(Convert.FromBase64String(url.Substring(22)))){
                        im.CacheOption=BitmapCacheOption.OnLoad;im.StreamSource=ms;im.EndInit();im.Freeze();return im;
                    }
                }
                Uri uri;
                if(!Uri.TryCreate(url,UriKind.Absolute,out uri)||uri.Scheme!="https"||
                    (uri.Host!="cdn.discordapp.com" && uri.Host!="media.discordapp.net"))return null;
                // A cached RPC login skips token exchange, which used to be the only TLS setup.
                if(System.Net.ServicePointManager.SecurityProtocol!=System.Net.SecurityProtocolType.SystemDefault)
                    System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
                im.UriSource=uri;im.EndInit();return im;
            }catch(Exception){return null;}
        }
        internal static Border Portrait(string name,string url,double size,int variant){
            var palette=new[]{"#414655","#514153","#374B48"};var g=new Grid();
            var initials=Text(String.IsNullOrWhiteSpace(name)?"?":System.Globalization.StringInfo.GetNextTextElement(name),size*.4,Ink,true);
            initials.HorizontalAlignment=HorizontalAlignment.Center;g.Children.Add(initials);
            var image=Avatar(url);
            if(image!=null){var img=new Image{Source=image,Stretch=Stretch.UniformToFill};img.ImageFailed+=delegate{img.Visibility=Visibility.Collapsed;};g.Children.Add(img);}
            g.Clip=new EllipseGeometry(new Point(size/2,size/2),size/2,size/2);
            var shell=Box(g,palette[(variant & 0x7fffffff)%3],0,size/2,false);shell.Width=size;shell.Height=size;return shell;
        }
        internal static void Name(DependencyObject e,string name){AutomationProperties.SetName(e,name);}
        internal static TextBlock Wrapped(string text){var t=Text(text,13,Muted);t.TextWrapping=TextWrapping.Wrap;t.LineHeight=21;return t;}
    }
}
