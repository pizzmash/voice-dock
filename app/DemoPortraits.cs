using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace VoiceDock
{
    // Three local, geometric avatars make the demo users distinguishable without network access.
    static class DemoPortraits
    {
        internal static string Make(int index)
        {
            Color[] backgrounds={Color.FromArgb(36,83,95),Color.FromArgb(94,63,102),Color.FromArgb(87,75,46),Color.FromArgb(66,70,99)};
            Color[] foregrounds={Color.FromArgb(129,232,211),Color.FromArgb(237,175,224),Color.FromArgb(255,214,135),Color.FromArgb(187,191,238)};
            using(var image=new Bitmap(48,48))
            using(var g=Graphics.FromImage(image))
            using(var brush=new SolidBrush(foregrounds[index]))
            using(var bytes=new MemoryStream())
            {
                g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(backgrounds[index]);
                if(index==0)g.FillEllipse(brush,10,10,28,28);
                else if(index==1)g.FillPolygon(brush,new Point[]{new Point(24,6),new Point(42,24),new Point(24,42),new Point(6,24)});
                else if(index==2)g.FillPolygon(brush,new Point[]{new Point(24,6),new Point(42,38),new Point(6,38)});
                else g.FillPolygon(brush,new Point[]{new Point(24,5),new Point(30,17),new Point(44,19),new Point(34,29),new Point(36,42),new Point(24,36),new Point(12,42),new Point(14,29),new Point(4,19),new Point(18,17)});
                image.Save(bytes,ImageFormat.Png);
                return "data:image/png;base64,"+Convert.ToBase64String(bytes.ToArray());
            }
        }
    }
}
