using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using Watchdog.TM;

// V4.9.0: PDF report of one sensor: a summary page with the trend and the share of normal, high and low readings,
// then optionally every reading, with the same columns and colours as the Excel export. Times are the server's local time.
public static class PdfReport
{
    public const int MaximumRows=20000,RowsPerPage=46;
    public const double Width=595,Height=842;
    const double M=40,R=Width-M;
    static readonly CultureInfo C=CultureInfo.InvariantCulture;
    static readonly XColor Ink=Rgb(0x17212E),Muted=Rgb(0x5C6877),Grid=Rgb(0xE1E6EB),Navy=Rgb(0x12355B),Line=Rgb(0x2A6FB5),Normal=Rgb(0x1E9E62),High=Rgb(0xE00000),Low=Rgb(0xF5C400),LowLine=Rgb(0xB08A00);
    static PdfReport(){GlobalFontSettings.UseWindowsFontsUnderWindows=true;}
    static XColor Rgb(int v)=>XColor.FromArgb(v>>16&255,v>>8&255,v&255);

    public sealed record Summary(int Normal,int High,int Low,int Invalid,int Simulated,double? Minimum,double? Average,double? Maximum)
    {
        public int Valid=>Normal+High+Low;
        // One decimal, adding up to exactly 100.0; a share that is not zero or not complete is never rounded to look so.
        public string[] Percent()
        {
            int[] n=[Normal,High,Low];if(Valid==0)return ["—","—","—"];
            var raw=n.Select(x=>x*1000d/Valid).ToArray();var tenth=raw.Select(x=>(int)x).ToArray();
            foreach(var i in Enumerable.Range(0,3).OrderByDescending(i=>raw[i]-tenth[i]).Take(1000-tenth.Sum()))tenth[i]++;
            return n.Select((x,i)=>x>0&&tenth[i]==0?"<0.1%":x<Valid&&tenth[i]==1000?">99.9%":(tenth[i]/10d).ToString("0.0",C)+"%").ToArray();
        }
    }
    static bool Usable(Sample s)=>s.Temperature is double v&&double.IsFinite(v)&&Exporter.IsValid(s.Quality);
    public static Summary Summarize(Sensor sensor,IReadOnlyList<Sample> rows)
    {
        int normal=0,high=0,low=0,invalid=0,simulated=0;double sum=0,min=double.MaxValue,max=double.MinValue;
        foreach(var s in rows)
        {
            if(s.Quality.StartsWith("SIMULATION"))simulated++;
            if(!Usable(s)){invalid++;continue;}
            var v=s.Temperature!.Value;sum+=v;min=Math.Min(min,v);max=Math.Max(max,v);
            switch(Exporter.Level(sensor,v,s.Quality)){case "High":high++;break;case "Low":low++;break;default:normal++;break;}
        }
        int n=normal+high+low;return new(normal,high,low,invalid,simulated,n>0?min:null,n>0?sum/n:null,n>0?max:null);
    }
    public static int Pages(int rows,bool readings)=>1+(readings?(rows+RowsPerPage-1)/RowsPerPage:0);

    public static void Write(string path,string site,Sensor sensor,Controller controller,DateTimeOffset from,DateTimeOffset to,IReadOnlyList<Sample> rows,bool readings,CancellationToken ct)
    {
        using var document=new PdfDocument();document.Options.CompressContentStreams=true;
        document.Info.Title="Temperature report - "+sensor.Name;document.Info.Creator="Watchdog TM";
        var summary=Summarize(sensor,rows);int pages=Pages(rows.Count,readings);var made=DateTime.Now;
        string When(DateTimeOffset t)=>t.ToLocalTime().ToString("dd MMM yyyy HH:mm",C);
        using var text=new Texts();
        void Page(int number,Action<Pen> draw)
        {
            ct.ThrowIfCancellationRequested();
            var page=document.AddPage();page.Width=XUnit.FromPoint(Width);page.Height=XUnit.FromPoint(Height);
            using var g=XGraphics.FromPdfPage(page);var p=new Pen(g,text);
            p.Box(0,0,Width,58,Navy);
            p.Text(M,28,"Watchdog TM",15,XColors.White,true);p.Text(M,44,site.Length>0?"Temperature report · "+site:"Temperature report",10,XColors.White,width:240);
            p.Text(R,28,sensor.Name,13,XColors.White,true,'r',300);p.Text(R,44,$"{When(from)} to {When(to)}",10,XColors.White,align:'r');
            p.Text(M,Height-24,"Created "+made.ToString("dd MMM yyyy HH:mm",C)+(summary.Simulated>0?" · Includes demonstration readings":""),8,Muted);
            p.Text(R,Height-24,$"Page {number} of {pages}",8,Muted,align:'r');
            draw(p);
        }
        Page(1,p=>First(p,sensor,controller,from,to,rows,summary));
        for(int n=1;n<pages;n++){int start=(n-1)*RowsPerPage;Page(n+1,p=>Readings(p,sensor,controller,rows,start));}
        ct.ThrowIfCancellationRequested();document.Save(path);
    }

    static void First(Pen p,Sensor sensor,Controller controller,DateTimeOffset from,DateTimeOffset to,IReadOnlyList<Sample> rows,Summary sum)
    {
        string Limit(double? v)=>v is double x?x.ToString("0.0##",C)+" °C":"Not set";
        string Value(double? v)=>v is double x?x.ToString("F"+Math.Clamp(sensor.Decimals,1,3),C)+" °C":"—";
        (string,string)[] facts=[("Sensor",sensor.Name),("Controller",controller.Name),("High limit",Limit(sensor.SoftwareHighLimit)),("Low limit",Limit(sensor.SoftwareLowLimit))];
        (string,string)[] key=[("Lowest",Value(sum.Minimum)),("Average",Value(sum.Average)),("Highest",Value(sum.Maximum)),("Readings",rows.Count.ToString("#,0",C))];
        for(int i=0;i<4;i++)
        {
            var x=M+i*131.5;p.Text(x,84,facts[i].Item1,8,Muted);p.Text(x,98,facts[i].Item2,11,Ink,true,width:122);
            p.Round(x,122,120.5,44,4,Rgb(0xF3F6F9));p.Text(x+9,134,key[i].Item1,8,Muted);p.Text(x+9,156,key[i].Item2,16,Ink,true);
        }
        p.Text(M,196,"Temperature trend",12,Ink,true);
        if(sum.Simulated>0)p.Text(R,196,"Includes demonstration readings, not real temperatures",9.5,High,true,'r');
        Chart(p,sensor,from,to,rows,sum);
        p.Text(M,478,"Share of readings",12,Ink,true);
        bool limits=sensor.SoftwareHighLimit.HasValue||sensor.SoftwareLowLimit.HasValue;
        if(sum.Valid==0){p.Text(M,500,"No valid readings in this period.",10,Muted);return;}
        if(!limits){p.Text(M,500,"Percentages need at least one alarm limit. Set High Alarm or Low Alarm for this sensor.",10,Muted);return;}
        int[] count=[sum.Normal,sum.High,sum.Low];XColor[] color=[Normal,High,Low];var percent=sum.Percent();
        const double cx=M+92,cy=586,r=80;double angle=-90;
        for(int i=0;i<3;i++)
        {
            if(count[i]==0)continue;var sweep=360d*count[i]/sum.Valid;
            if(count[i]==sum.Valid)p.G.DrawEllipse(new XSolidBrush(color[i]),cx-r,cy-r,2*r,2*r);else p.G.DrawPie(new XSolidBrush(color[i]),cx-r,cy-r,2*r,2*r,angle,sweep);
            angle+=sweep;
        }
        angle=-90;if(count.Count(x=>x>0)>1)for(int i=0;i<3;i++){angle+=360d*count[i]/sum.Valid;if(count[i]>0&&count[i]*50>=sum.Valid)p.Line(cx,cy,cx+r*1.02*Math.Cos(angle*Math.PI/180),cy+r*1.02*Math.Sin(angle*Math.PI/180),XColors.White,1.2);}
        p.G.DrawEllipse(XBrushes.White,cx-50,cy-50,100,100);
        p.Text(cx,cy+2,percent[0],19,Ink,true,'c');p.Text(cx,cy+16,"Normal",9,Muted,align:'c');
        const double tx=M+225;double y=524;p.Text(tx,y,"Status",8,Muted);p.Text(tx+200,y,"Readings",8,Muted,align:'r');p.Text(R,y,"Percent",8,Muted,align:'r');
        string[] names=["Normal","High"+(sensor.SoftwareHighLimit.HasValue?$" (above {Limit(sensor.SoftwareHighLimit)})":" (no limit set)"),"Low"+(sensor.SoftwareLowLimit.HasValue?$" (below {Limit(sensor.SoftwareLowLimit)})":" (no limit set)")];
        for(int i=0;i<3;i++)
        {
            p.Line(tx,y+8,R,y+8,Grid,.6);y+=27;p.Round(tx,y-9,10,10,2,color[i]);p.Text(tx+17,y,names[i],10.5,Ink,width:128);
            p.Text(tx+200,y,count[i].ToString("#,0",C),10.5,Ink,align:'r');p.Text(R,y,percent[i],12,Ink,true,'r');
        }
        p.Line(tx,y+9,R,y+9,Grid,.6);
        if(sum.Invalid>0)p.Text(tx,y+26,$"{sum.Invalid.ToString("#,0",C)} offline or invalid readings are not counted in the percentages.",8.5,Muted);
        p.Text(tx,y+(sum.Invalid>0?40:26),"Uses the alarm limits set when this report was created.",8.5,Muted);
    }

    static readonly int[] StepMinutes=[1,2,5,10,15,30,60,120,240,360,720,1440,2880,7200];
    static void Chart(Pen p,Sensor sensor,DateTimeOffset from,DateTimeOffset to,IReadOnlyList<Sample> rows,Summary sum)
    {
        const double x0=M+30,x1=R-52,top=222,bottom=424;
        if(sum.Valid==0){p.Text((x0+x1)/2,(top+bottom)/2,"No valid readings in this period",10,Muted,align:'c');return;}
        double lo=sum.Minimum!.Value,hi=sum.Maximum!.Value;
        foreach(var l in new[]{sensor.SoftwareHighLimit,sensor.SoftwareLowLimit})if(l is double v){lo=Math.Min(lo,v);hi=Math.Max(hi,v);}
        double raw=Math.Max(hi-lo,1)/5,size=Math.Pow(10,Math.Floor(Math.Log10(raw))),step=new[]{1d,2,5,10}.First(k=>k*size>=raw*.999)*size;
        double min=Math.Floor(lo/step-.25)*step,max=Math.Ceiling(hi/step+.25)*step,span=Math.Max((to-from).TotalSeconds,1);
        double X(DateTimeOffset t)=>x0+(t-from).TotalSeconds/span*(x1-x0);double Y(double v)=>bottom-(v-min)/(max-min)*(bottom-top);

        // Same rule as the Trends page: a pause clearly longer than the usual spacing is a gap, not a line.
        var good=rows.Where(Usable).ToList();var pauses=good.Zip(good.Skip(1),(a,b)=>(b.At-a.At).TotalSeconds).Order().ToArray();
        double gap=Math.Max(sensor.SampleSeconds,Math.Min(600,pauses.Length>0?pauses[pauses.Length/2]:0))*1.5+1;
        var segments=new List<List<Sample>>();var part=new List<Sample>();void End(){if(part.Count>0)segments.Add(part);part=[];}
        foreach(var s in rows){if(!Usable(s)){End();continue;}if(part.Count>0&&(s.At-part[^1].At).TotalSeconds>gap)End();part.Add(s);}End();
        var empty=new List<(double A,double B)>();double last=x0;
        foreach(var s in segments){empty.Add((last,X(s[0].At)));last=X(s[^1].At);}
        empty.Add((last,x1));empty.RemoveAll(e=>e.B-e.A<=Math.Max(1.2,gap/span*(x1-x0)));
        foreach(var e in empty)p.Box(e.A,top,e.B-e.A,bottom-top,Rgb(0xEEF1F4));

        for(int i=0;i<=(int)Math.Round((max-min)/step);i++){var v=min+i*step;p.Line(x0,Y(v),x1,Y(v),Grid,.6);p.Text(x0-6,Y(v)+3,Math.Round(v,6).ToString("0.##",C),8,Muted,align:'r');}
        p.Text(x0-6,top-8,"°C",8,Muted,align:'r');
        var minutes=StepMinutes.FirstOrDefault(m=>span/60/m<=7,7200);DateTime a=from.LocalDateTime,b=to.LocalDateTime;
        for(var t=a.Date.AddMinutes(Math.Ceiling((a-a.Date).TotalMinutes/minutes)*minutes);t<=b;t=t.AddMinutes(minutes))
        {
            if(TimeZoneInfo.Local.IsInvalidTime(t))continue;var x=X(new DateTimeOffset(t));if(x<x0-.5||x>x1+.5)continue;
            p.Line(x,bottom,x,bottom+3,Muted,.6);bool day=t.TimeOfDay==TimeSpan.Zero;
            p.Text(x,bottom+13,minutes>=1440||day&&span>7200?t.ToString("dd MMM",C):t.ToString("HH:mm",C),8,Muted,align:'c');
        }
        double high=sensor.SoftwareHighLimit is double h?Y(h):double.NaN,low=sensor.SoftwareLowLimit is double w?Y(w):double.NaN,highText=high,lowText=low;
        if(lowText-highText<10){var middle=(highText+lowText)/2;highText=middle-5;lowText=middle+5;}
        if(!double.IsNaN(high)){p.Line(x0,high,x1,high,High,1,true);p.Text(x1+5,highText+3,"High "+sensor.SoftwareHighLimit!.Value.ToString("0.0##",C),8,Ink,true);}
        if(!double.IsNaN(low)){p.Line(x0,low,x1,low,LowLine,1,true);p.Text(x1+5,lowText+3,"Low "+sensor.SoftwareLowLimit!.Value.ToString("0.0##",C),8,Ink,true);}

        var pen=new XPen(Line,1.4){LineJoin=XLineJoin.Round};
        foreach(var s in segments)
        {
            // Long periods: keep the first, lowest, highest and last reading of every half point, so no peak is lost.
            var points=s.Count<1200?s:s.GroupBy(q=>(int)(X(q.At)*2)).SelectMany(q=>new[]{q.First(),q.MinBy(z=>z.Temperature)!,q.MaxBy(z=>z.Temperature)!,q.Last()}.Distinct().OrderBy(z=>z.At)).ToList();
            if(points.Count>1)p.G.DrawLines(pen,points.Select(q=>new XPoint(X(q.At),Y(q.Temperature!.Value))).ToArray());
            else p.G.DrawEllipse(new XSolidBrush(Line),X(points[0].At)-1.2,Y(points[0].Temperature!.Value)-1.2,2.4,2.4);
        }
        var outline=new XPen(Ink,.4);
        foreach(var level in new[]{"High","Low"})
            foreach(var group in good.Where(s=>Exporter.Level(sensor,s.Temperature,s.Quality)==level).GroupBy(s=>(int)(X(s.At)/2)))
            {
                var s=(level=="High"?group.MaxBy(q=>q.Temperature):group.MinBy(q=>q.Temperature))!;
                p.G.DrawEllipse(outline,new XSolidBrush(level=="High"?High:Low),X(s.At)-2.5,Y(s.Temperature!.Value)-2.5,5,5);
            }
        double lx=x0;const double ly=bottom+30;
        void Key(string label,XColor color,bool box){if(box)p.Box(lx,ly-7,10,8,color);else p.G.DrawEllipse(outline,new XSolidBrush(color),lx+2,ly-6,5,5);p.Text(lx+14,ly,label,8,Muted);lx+=label.Length*4.1+30;}
        if(sum.High>0)Key("High reading",High,false);if(sum.Low>0)Key("Low reading",Low,false);if(empty.Count>0)Key("No valid readings",Rgb(0xD5DBE1),true);
    }

    static void Readings(Pen p,Sensor sensor,Controller controller,IReadOnlyList<Sample> rows,int start)
    {
        (string Title,double X,char Align,double Width)[] columns=[("Sensor",M+6,'l',100),("Controller",M+112,'l',95),("Date",M+213,'l',60),("Time",M+278,'l',50),("Temperature °C",M+408,'r',80),("Quality / status",M+424,'l',88)];
        p.Text(M,84,"Readings",12,Ink,true);p.Box(M,93,R-M,16,Rgb(0xE8EEF4));
        foreach(var c in columns)p.Text(c.X,104,c.Title,8.5,Ink,true,c.Align);
        double y=104;
        for(int i=start;i<Math.Min(rows.Count,start+RowsPerPage);i++)
        {
            y+=14.2;var s=rows[i];var t=s.At.ToLocalTime();var level=Exporter.Level(sensor,s.Temperature,s.Quality);
            if(level!="")p.Box(M+330,y-10.2,86,14.2,level=="High"?High:XColor.FromArgb(255,255,0));
            string[] cells=[sensor.Name,controller.Name,t.ToString("yyyy-MM-dd",C),t.ToString("HH:mm:ss",C),s.Temperature?.ToString("0.0##",C)??"",s.Quality];
            for(int k=0;k<6;k++){var c=columns[k];bool marked=k==4&&level!="";p.Text(c.X,y,cells[k],8.5,marked&&level=="High"?XColors.White:Ink,marked,c.Align,c.Width);}
            p.Line(M,y+4,R,y+4,Grid,.4);
        }
    }

    // Keeps fonts, shortened names and pictures of names in other scripts for the whole document.
    sealed class Texts:IDisposable
    {
        readonly Dictionary<(double,bool),XFont> fonts=[];readonly Dictionary<(string,double,bool,int),(XImage Image,MemoryStream Data)> images=[];readonly Dictionary<(string,double,bool,double),string> fitted=[];
        public XFont Font(double size,bool bold)=>fonts.TryGetValue((size,bold),out var f)?f:fonts[(size,bold)]=new XFont("Arial",size,bold?XFontStyleEx.Bold:XFontStyleEx.Regular);
        // Arabic and other joined or right-to-left scripts need shaping that the PDF library lacks, so Windows draws them.
        public static bool Plain(string s)=>s.All(ch=>ch<0x250||ch is >='\u0370' and <'\u0530'||ch is >='\u2010' and <'\u2123');
        public string Fit(XGraphics g,string s,double size,bool bold,double width)
        {
            if(fitted.TryGetValue((s,size,bold,width),out var done))return done;var result=s;
            if(g.MeasureString(s,Font(size,bold)).Width>width){int n=s.Length;while(n>1&&g.MeasureString(s[..n]+"…",Font(size,bold)).Width>width)n--;result=s[..n].TrimEnd()+"…";}
            return fitted[(s,size,bold,width)]=result;
        }
        public XImage Picture(string s,double size,bool bold,XColor color)
        {
            var key=(s,size,bold,color.R<<16|color.G<<8|color.B);if(images.TryGetValue(key,out var known))return known.Image;
            const float scale=4;using var font=new System.Drawing.Font("Arial",(float)size*scale,bold?System.Drawing.FontStyle.Bold:System.Drawing.FontStyle.Regular,System.Drawing.GraphicsUnit.Pixel);
            using var format=new System.Drawing.StringFormat(System.Drawing.StringFormat.GenericTypographic);System.Drawing.SizeF need;
            using(var probe=new System.Drawing.Bitmap(1,1))using(var g=System.Drawing.Graphics.FromImage(probe))need=g.MeasureString(s,font,8000,format);
            using var bitmap=new System.Drawing.Bitmap((int)need.Width+8,(int)need.Height+4,PixelFormat.Format32bppArgb);
            using(var g=System.Drawing.Graphics.FromImage(bitmap))using(var brush=new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(color.R,color.G,color.B))){g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;g.DrawString(s,font,brush,2,0,format);}
            var data=new MemoryStream();bitmap.Save(data,ImageFormat.Png);data.Position=0;var image=XImage.FromStream(data);images[key]=(image,data);return image;
        }
        public void Dispose(){foreach(var i in images.Values){i.Image.Dispose();i.Data.Dispose();}}
    }
    sealed class Pen(XGraphics g,Texts texts)
    {
        public XGraphics G=>g;
        public void Text(double x,double y,string s,double size,XColor color,bool bold=false,char align='l',double width=0)
        {
            if(s.Length==0)return;
            if(!Texts.Plain(s))
            {
                var image=texts.Picture(s,size,bold,color);double w=image.PixelWidth/4d,h=image.PixelHeight/4d,fit=width>0&&w>width?width/w:1;w*=fit;h*=fit;
                g.DrawImage(image,align=='r'?x-w:align=='c'?x-w/2:x,y-h*.8,w,h);return;
            }
            if(width>0)s=texts.Fit(g,s,size,bold,width);
            g.DrawString(s,texts.Font(size,bold),new XSolidBrush(color),x,y,new XStringFormat{Alignment=align=='r'?XStringAlignment.Far:align=='c'?XStringAlignment.Center:XStringAlignment.Near,LineAlignment=XLineAlignment.BaseLine});
        }
        public void Line(double x0,double y0,double x1,double y1,XColor color,double width,bool dashed=false){var pen=new XPen(color,width);if(dashed){pen.DashStyle=XDashStyle.Custom;pen.DashPattern=[4,3];}g.DrawLine(pen,x0,y0,x1,y1);}
        public void Box(double x,double y,double w,double h,XColor color)=>g.DrawRectangle(new XSolidBrush(color),x,y,w,h);
        public void Round(double x,double y,double w,double h,double r,XColor color)=>g.DrawRoundedRectangle(new XSolidBrush(color),x,y,w,h,2*r,2*r);
    }
}
