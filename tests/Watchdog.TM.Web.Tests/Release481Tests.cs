using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Watchdog.TM;

// V4.8.1: Excel exports without time-zone columns, with high temperatures in red and low temperatures in yellow.
public static class Release481Tests
{
 public static void Run()
 {
  void Check(bool ok,string name){if(!ok)throw new Exception("FAIL 4.8.1 "+name);Console.WriteLine("PASS 4.8.1 "+name);}
  var dir=Environment.GetEnvironmentVariable("WATCHDOG_EXPORT_DIR")??Path.Combine(Path.GetTempPath(),"tm-481-"+Guid.NewGuid());Directory.CreateDirectory(dir);
  var plc=new Controller{Name="Test PLC"};var s=new Sensor{Name="Fridge 01",ControllerId=plc.Id,SoftwareHighLimit=8,SoftwareLowLimit=2};
  Check(Exporter.Level(s,8,"VALID")==""&&Exporter.Level(s,2,"VALID")==""&&Exporter.Level(s,8.1,"VALID")=="High"&&Exporter.Level(s,1.9,"VALID")=="Low","a temperature exactly at a limit is not marked");
  Check(Exporter.Level(s,20,"STALE")==""&&Exporter.Level(s,null,"OFFLINE")==""&&Exporter.Level(null,20,"VALID")==""&&Exporter.Level(new(),99,"VALID")=="","invalid readings, removed sensors and limits that are off are not marked");
  var at=new DateTimeOffset(new DateTime(2026,12,24,23,50,0,DateTimeKind.Local));(double? T,string Q)[] data=[(4.6,"VALID"),(9.2,"VALID"),(1.4,"VALID"),(8,"VALID"),(null,"OFFLINE")];
  string Fill(IXLCell c)=>c.Style.Fill.PatternType==XLFillPatternValues.None?"":c.Style.Fill.BackgroundColor.Color.ToArgb().ToString("X8");
  void Same(IXLWorksheet w,int date,int time,int temp,string what)
  {
   Check(Fill(w.Cell(2,temp))==""&&Fill(w.Cell(3,temp))=="FFFF0000"&&Fill(w.Cell(4,temp))=="FFFFFF00"&&Fill(w.Cell(5,temp))==""&&Fill(w.Cell(6,temp))=="",what+": only the high temperature is red and only the low one is yellow");
   Check(w.Cell(3,temp).GetDouble()==9.2&&w.Cell(6,temp).IsEmpty(),what+": marked cells stay numbers and invalid readings stay blank");
   Check(w.Cell(2,date).GetFormattedString()=="2026-12-24"&&w.Cell(2,time).GetFormattedString()=="23:50:00"&&w.Cell(4,date).GetFormattedString()=="2026-12-25"&&w.Cell(4,time).GetFormattedString()=="00:10:00",what+": date and time are local, also across midnight");
   var headers=w.Row(1).CellsUsed().Select(x=>x.GetString()).ToArray();Check(!headers.Any(x=>x.Contains("UTC")||x.Contains("zone",StringComparison.OrdinalIgnoreCase)),what+": no time-zone or UTC columns");
  }
  var store=new Store(Path.Combine(dir,Guid.NewGuid()+".db"));for(int i=0;i<data.Length;i++)store.Sample(new(s.Id,at.AddMinutes(i*10),data[i].T,data[i].Q));
  var one=Path.Combine(dir,"trend.xlsx");Exporter.Export(store,s,plc,at.AddMinutes(-1),at.AddHours(2),one,default);
  using(var book=new XLWorkbook(one)){var w=book.Worksheet(1);Same(w,3,4,5,"trend export");Check(w.LastColumnUsed()!.ColumnNumber()==6,"trend export: six columns remain");}
  var rows=data.Select((x,i)=>new PlcHistoryEndpoints.StoredHistory(plc.Id,plc.Name,s.Id,s.Name,Store.Utc(at.AddMinutes(i*10)),x.T,x.Q,i+1,"PLC"));
  var all=Path.Combine(dir,"history.xlsx");PlcHistoryEndpoints.WriteWorkbook(all,rows,new Dictionary<Guid,Sensor>{{s.Id,s}},default);
  using(var book=new XLWorkbook(all))Same(book.Worksheet(1),5,6,7,"history export");
  foreach(var file in new[]{one,all})using(var d=SpreadsheetDocument.Open(file,false)){var errors=new OpenXmlValidator().Validate(d).Select(x=>x.Description).ToArray();if(errors.Length>0)Console.WriteLine(string.Join("\n",errors.Take(5)));Check(errors.Length==0,Path.GetFileName(file)+" is a valid Excel file");}
 }
}
