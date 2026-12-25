using PdfSharp.Pdf.IO;
using Watchdog.TM;

// V4.9.0: PDF report with the trend, the share of normal, high and low readings, and the Excel table.
public static class Release490Tests
{
 public static void Run()
 {
  void Check(bool ok,string name){if(!ok)throw new Exception("FAIL 4.9.0 "+name);Console.WriteLine("PASS 4.9.0 "+name);}
  var dir=Environment.GetEnvironmentVariable("WATCHDOG_EXPORT_DIR")??Path.Combine(Path.GetTempPath(),"tm-490-"+Guid.NewGuid());Directory.CreateDirectory(dir);
  var plc=new Controller{Name="Test PLC"};var s=new Sensor{Name="Fridge 01",ControllerId=plc.Id,SoftwareHighLimit=8,SoftwareLowLimit=2,SampleSeconds=600};
  var day=new DateTimeOffset(new DateTime(2026,12,24,0,0,0,DateTimeKind.Local));
  Sample At(double minutes,double? t,string q="VALID")=>new(s.Id,day.AddMinutes(minutes),t,q);

  var sum=PdfReport.Summarize(s,[At(0,8),At(1,2),At(2,8.1),At(3,1.9),At(4,null,"OFFLINE"),At(5,5,"STALE")]);
  Check(sum is{Normal:2,High:1,Low:1,Invalid:2,Valid:4}&&sum.Minimum==1.9&&sum.Maximum==8.1&&Math.Abs(sum.Average!.Value-5)<1e-9,"counts exclude offline and stale readings, and a reading at a limit is normal");
  string P(int n,int h,int l)=>string.Join(" ",new PdfReport.Summary(n,h,l,0,0,1,1,1).Percent());
  Check(P(131,7,3)=="92.9% 5.0% 2.1%"&&P(1,1,1)=="33.4% 33.3% 33.3%"&&P(10,0,0)=="100.0% 0.0% 0.0%","percentages add up to 100");
  Check(P(43199,1,0)==">99.9% <0.1% 0.0%","one high reading in a month is not rounded away");
  Check(P(0,0,0)=="— — —"&&PdfReport.Summarize(s,[]).Average==null,"no readings give no percentages");
  Check(PdfReport.Summarize(s,[At(0,9,"SIMULATION / VALID")]) is{High:1,Simulated:1},"demonstration readings are marked and counted as demonstration");

  int File(string name,Sensor sensor,DateTimeOffset to,IReadOnlyList<Sample> rows,bool all,string site="Main site"){var path=Path.Combine(dir,name+".pdf");PdfReport.Write(path,site,sensor,plc,day,to,rows,all,default);using var pdf=PdfReader.Open(path,PdfDocumentOpenMode.Import);return pdf.PageCount;}
  double Wave(int i)=>Math.Round(4.6+.7*Math.Sin(i/3.2)+(i is >=54 and <66?5.4*Math.Sin((i-54)/12d*Math.PI):0)-(i is >=108 and <114?3.6*Math.Sin((i-108)/6d*Math.PI):0),1);
  var rows=Enumerable.Range(0,144).Select(i=>i is >=84 and <87?At(i*10,null,"OFFLINE"):At(i*10,Wave(i))).ToList();var end=day.AddDays(1);
  Check(File("day",s,end,rows,true)==5&&File("day-summary",s,end,rows,false)==1,"one day has a summary and four table pages, or the summary alone");
  Check(PdfReport.Pages(46,true)==2&&PdfReport.Pages(47,true)==3&&PdfReport.Pages(0,true)==1,"a full last page is not followed by an empty one");
  var month=Enumerable.Range(0,44640).Select(i=>At(i,Wave(i/10%144))).ToList();var clock=System.Diagnostics.Stopwatch.StartNew();
  Check(File("month-summary",s,day.AddDays(31),month,false)==1&&new FileInfo(Path.Combine(dir,"month-summary.pdf")).Length<2_000_000,"a month of one-minute readings gives a small summary");
  Check(File("month-maximum",s,day.AddDays(31),month.Take(PdfReport.MaximumRows).ToList(),true)==436,"the largest full report is complete");Console.WriteLine($"     both month reports: {clock.ElapsedMilliseconds} ms");
  var arabic=new Sensor{Name="ثلاجة الأدوية 01",ControllerId=plc.Id,SoftwareHighLimit=8,SampleSeconds=600};
  Check(File("arabic",arabic,end,rows,true,"مستشفى")==5,"names in Arabic and one missing limit");
  var none=new Sensor{Name="A refrigerator with a very long descriptive name on the first floor beside the laboratory",ControllerId=plc.Id};
  Check(File("no-limits",none,end,rows,true)==5&&File("empty",s,end,[],true)==1&&File("offline",s,end,[At(0,null,"OFFLINE")],true)==2&&File("single",s,end,[At(5,4)],false)==1,"no limits, no readings, only offline readings and a single reading");
  Check(File("flat",s,day.AddMinutes(3),[At(0,4,"SIMULATION / VALID"),At(1,4,"SIMULATION / VALID")],false)==1,"constant temperature over a few minutes");
  using(var stop=new CancellationTokenSource()){stop.Cancel();var path=Path.Combine(dir,"cancel.pdf");try{PdfReport.Write(path,"",s,plc,day,end,rows,true,stop.Token);throw new Exception("cancelled report completed");}catch(OperationCanceledException){Check(!System.IO.File.Exists(path),"a cancelled report leaves no file");}}
  var viewer=new Access.Principal("x","Viewer",false,new HashSet<string>{Access.Trends},false,new HashSet<Guid>{s.Id});var exporter=viewer with{Permissions=new HashSet<string>{Access.Export}};
  Check(Access.Check(viewer,"GET export/{id:guid}/pdf",s.Id)!=null&&Access.Check(exporter,"GET export/{id:guid}/pdf",s.Id)==null&&Access.Check(exporter,"GET export/{id:guid}/pdf",Guid.NewGuid())!=null,"the report needs the export permission and access to the sensor");
 }
}
