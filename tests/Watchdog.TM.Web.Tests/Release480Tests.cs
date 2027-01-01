using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Watchdog.TM;

// A Modbus TCP slave with DVP register addresses. It records every write so tests can prove what was NOT written.
public sealed class FakePlc:IDisposable
{
 readonly TcpListener listener;readonly CancellationTokenSource stop=new();readonly ushort[] memory=new ushort[65536];
 public readonly List<(int Address,ushort[] Values)> Writes=[];public volatile bool Refuse,Mute,Forget;public int Port{get;}
 public ushort this[int d]{get{lock(memory)return memory[0x1000+d];}set{lock(memory)memory[0x1000+d]=value;}}
 public int WriteCount{get{lock(Writes)return Writes.Count;}}
 public FakePlc(int port=0){listener=new(IPAddress.Loopback,port);listener.Start();Port=((IPEndPoint)listener.LocalEndpoint).Port;_=Accept();}
 async Task Accept(){while(!stop.IsCancellationRequested){TcpClient x;try{x=await listener.AcceptTcpClientAsync(stop.Token);}catch{return;}_=Serve(x);}}
 async Task Serve(TcpClient client)
 {
  using(client)try{var stream=client.GetStream();while(true){
   var h=new byte[7];await stream.ReadExactlyAsync(h,stop.Token);var p=new byte[(h[4]<<8|h[5])-1];await stream.ReadExactlyAsync(p,stop.Token);if(Mute)continue;
   int address=p[1]<<8|p[2],count=p[3]<<8|p[4];byte[] r;
   if(p[0]==3){r=new byte[2+count*2];r[0]=3;r[1]=(byte)(count*2);lock(memory)for(int i=0;i<count;i++){r[2+i*2]=(byte)(memory[address+i]>>8);r[3+i*2]=(byte)memory[address+i];}}
   else if(p[0]==16&&!Refuse){var v=Enumerable.Range(0,count).Select(i=>(ushort)(p[6+i*2]<<8|p[7+i*2])).ToArray();lock(Writes)Writes.Add((address,v));if(!Forget)lock(memory)v.CopyTo(memory,address);r=p[..5];}
   else r=[(byte)(p[0]|0x80),2];
   h[4]=0;h[5]=(byte)(r.Length+1);await stream.WriteAsync(h.Concat(r).ToArray(),stop.Token);}}catch{}
 }
 public void Dispose(){stop.Cancel();listener.Stop();}
}

// V4.8.0: alarm limits sent to a PLC.
public static class Release480Tests
{
 public static async Task Run()
 {
  void Check(bool ok,string name){if(!ok)throw new Exception("FAIL 4.8.0 "+name);Console.WriteLine("PASS 4.8.0 "+name);}
  bool Refused(Configuration c,string part){try{PlcLimits.Validate(c);return false;}catch(ArgumentException e){return e.Message.Contains(part);}}
  short S(ushort v)=>unchecked((short)v);

  // Conversion
  var f=new Sensor{Name="Fridge",Multiplier=.1,TemperatureOffset=4196,SoftwareHighLimit=11,SoftwareLowLimit=2};
  Check(PlcLimits.Words(f).SequenceEqual(new ushort[]{110,20,1,0}),"11 and 2 °C become 110 and 20; the low alarm stays off until it is ticked");
  f.PlcLowAlarm=true;Check(PlcLimits.Words(f)[3]==1,"the low alarm can be turned on");
  f.SoftwareLowLimit=-18.5;Check(S(PlcLimits.Words(f)[1])==-185,"negative limits are sent as signed values");
  f.SoftwareHighLimit=null;f.SoftwareLowLimit=null;Check(PlcLimits.Words(f) is [32767,0x8000,0,0],"limits that are off are switched off and can never trip");
  var same=true;foreach(var m in new[]{.1,.01,1d})foreach(var o in new[]{0,.5,-.3})for(var limit=-5.0;limit<12;limit+=.07)
  {
   var x=new Sensor{Multiplier=m,Offset=o,SoftwareHighLimit=limit,SoftwareLowLimit=limit};int h=PlcLimits.Raw(x,limit,true),l=PlcLimits.Raw(x,limit,false);
   for(int raw=h-3;raw<=h+4;raw++){var t=Math.Round(raw*m+o,9);var lim=Math.Round(limit,9);same&=(raw>h)==(t>lim)&&(raw<l)==(t<lim);}
  }
  Check(same,"the PLC comparison gives the same answer as Watchdog for every raw value, multiplier and correction");
  try{PlcLimits.Raw(new Sensor{Multiplier=.1},5000,true);Check(false,"an impossible limit is refused");}catch(ArgumentException){Check(true,"an impossible limit is refused");}

  // Register rules
  Configuration Two(int? a,int? b,Action<Configuration>? change=null)
  {
   var c=new Configuration();c.Settings.Simulation=false;var p=new Controller{Name="F1",Protocol=Protocol.TCP,Host="10.0.0.1",SendLimits=true};c.Controllers.Add(p);
   c.Sensors.Add(new(){Name="A",ControllerId=p.Id,Multiplier=.1,TemperatureOffset=4196,PlcLimitRegister=a,SoftwareHighLimit=8});c.Sensors.Add(new(){Name="B",ControllerId=p.Id,Multiplier=.1,TemperatureOffset=4197,PlcLimitRegister=b});change?.Invoke(c);return c;
  }
  PlcLimits.Validate(Two(420,425));PlcLimits.Validate(Two(408,595));Check(true,"separate blocks inside D408 to D599 are accepted");
  Check(Refused(Two(420,424),"same registers"),"overlapping blocks are refused");
  foreach(var bad in new[]{0,100,407,596,2000,4900,-1,70000})Check(Refused(Two(bad,null),"D408"),$"D{bad} is refused: only D408 to D599 can be written");
  Check(Refused(Two(420,null,c=>c.Sensors[1].TemperatureOffset=0x1000+422),"temperature register"),"a block over a temperature register is refused");
  Check(Refused(Two(420,null,c=>c.Controllers[0].History=new(){Enabled=true,HeaderAddress=0x1000+424,HeaderWords=5,BufferAddress=0x1000+2000,Capacity=6,RecordWords=11}),"PLC history"),"a block over the PLC history is refused");
  Check(Refused(Two(420,null,c=>c.Sensors[0].Format=ValueFormat.Float32),"16-bit"),"a 32-bit temperature is refused");
  Check(Refused(Two(420,null,c=>c.Sensors[0].Multiplier=-.1),"16-bit"),"a negative multiplier is refused");
  Check(Refused(Two(420,420,c=>{var p=new Controller{Name="copy",Protocol=Protocol.TCP,Host="10.0.0.1"};c.Controllers.Add(p);c.Sensors[1].ControllerId=p.Id;}),"same registers"),"the same PLC entered twice cannot share a block");

  // Real Modbus TCP through the same state and worker as the Windows service
  var plc=new FakePlc();
  try
  {
   var dir=Path.Combine(Path.GetTempPath(),"tm-limits-"+Guid.NewGuid());Directory.CreateDirectory(dir);
   var start=new Configuration();start.Settings.Simulation=false;var ctl=new Controller{Name="Test PLC",Protocol=Protocol.TCP,Host="127.0.0.1",TcpPort=plc.Port,TimeoutMs=300,Retries=0,PollSeconds=1};start.Controllers.Add(ctl);
   var one=new Sensor{Name="Fridge-01",ControllerId=ctl.Id,TemperatureOffset=4196,Multiplier=.1,SoftwareHighLimit=11,SoftwareLowLimit=2};var two=new Sensor{Name="Fridge-02",ControllerId=ctl.Id,TemperatureOffset=4197,Multiplier=.1};start.Sensors.AddRange([one,two]);
   new Store(Path.Combine(dir,"watchdog.db")).Save(start,"Test","fixture");
   var state=new ServerState(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Storage:DataDirectory",dir}}).Build());
   await state.StartAsync(default);var worker=new PlcLimitWorker(state){RecheckSeconds=2,RetrySeconds=1};await worker.StartAsync(default);
   async Task<bool> Until(Func<bool> done,int seconds=15){for(int i=0;i<seconds*20;i++){if(done())return true;await Task.Delay(50);}return false;}
   string State()=>worker.Status(one.Id)?.State??"";
   async Task<(int Code,string Text)> Call(Task<IResult> t){var r=await t;return ((r as IStatusCodeHttpResult)?.StatusCode??200,JsonSerializer.Serialize((r as IValueHttpResult)?.Value));}
   PlcLimitInput Input(bool on,int? a=420,int? b=null,bool low=false,string? rev=null)=>new(rev??state.Revision,on,[new(one.Id,a,low),new(two.Id,b,false)]);
   async Task Edit(Action<Configuration> change){await state.Gate.WaitAsync();try{var c=state.Clone();change(c);await state.Save(c,"test edit");}finally{state.Gate.Release();}}
   Sensor Live()=>state.Engine.Config.Sensors.First(x=>x.Id==one.Id);
   try
   {
    await Task.Delay(1500);Check(plc.WriteCount==0&&worker.Status(one.Id)is null,"off by default: limits set in Watchdog are not sent");
    Check((await Call(PlcLimitEndpoints.Test(state,ctl.Id,Input(false),default))) is (200,var before)&&before.Contains("expected 17493")&&before.Contains("\"ready\":false"),"the check explains that the PLC program is missing");
    Check((await Call(PlcLimitEndpoints.Save(state,ctl.Id,Input(true,rev:"stale")))).Code==409,"stale revision is refused");
    Check((await Call(PlcLimitEndpoints.Save(state,ctl.Id,Input(true,a:null)))).Code==400,"sending without a register is refused");
    Check((await Call(PlcLimitEndpoints.Save(state,ctl.Id,Input(true,a:2000)))).Code==400&&!state.Engine.Config.Controllers[0].SendLimits,"a register outside the allowed range is not saved");

    plc[420]=777;Check((await Call(PlcLimitEndpoints.Save(state,ctl.Id,Input(true)))).Code==200,"sending is turned on");
    Check(await Until(()=>State()=="NotReady")&&worker.Status(one.Id)!.Message.Contains("D424 is 0"),"a PLC without the limit program is reported");
    await Task.Delay(2500);Check(plc.WriteCount==0&&plc[420]==777,"nothing is ever written without the setup mark");

    plc[424]=PlcLimits.SetupMark;Check(await Until(()=>State()=="Confirmed"),"limits are sent after the PLC program is ready");
    Check(plc[420]==110&&plc[421]==20&&plc[422]==1&&plc[423]==0&&plc[424]==PlcLimits.SetupMark,"D420 to D423 hold the limits and the mark is unchanged");
    Check(plc.WriteCount==1&&plc.Writes[0].Address==0x1000+420&&plc.Writes[0].Values.Length==4,"one write of exactly four registers");
    // The audit line is stored just after the status changes, so wait for it.
    Check(await Until(()=>state.Store.Audits().Any(x=>x.Contains("Fridge-01")&&x.Contains("D420-D423")&&x.Contains("confirmed"))),"the write is in the audit history");
    await Task.Delay(4500);Check(plc.WriteCount==1&&State()=="Confirmed","later checks read only: equal values are not written again");
    Check((await Call(PlcLimitEndpoints.Test(state,ctl.Id,Input(true),default))) is (200,var ready)&&ready.Contains("\"ready\":true")&&plc.WriteCount==1,"the check is read-only and reports ready");

    await Edit(c=>c.Sensors.First(x=>x.Id==one.Id).SoftwareHighLimit=9.5);Check(await Until(()=>plc[420]==95),"a changed limit is sent");
    await Edit(c=>c.Sensors.First(x=>x.Id==one.Id).PlcLowAlarm=true);Check(await Until(()=>plc[423]==1),"the low alarm switch is sent");
    plc[420]=300;Check(await Until(()=>plc[420]==95),"a value changed in the PLC is put back");
    await Edit(c=>c.Sensors.First(x=>x.Id==one.Id).SoftwareHighLimit=null);Check(await Until(()=>plc[422]==0)&&S(plc[420])==32767,"a limit turned off in Watchdog is off in the PLC");
    await Edit(c=>c.Sensors.First(x=>x.Id==one.Id).SoftwareHighLimit=11);Check(await Until(()=>plc[420]==110&&State()=="Confirmed"),"and it comes back on");

    // Failures
    plc.Forget=true;await Edit(c=>c.Sensors.First(x=>x.Id==one.Id).SoftwareHighLimit=8);
    Check(await Until(()=>State()=="NotSent")&&worker.Status(one.Id)!.Message.Contains("read back"),"a value that does not stay in the PLC is not reported as confirmed");
    plc.Forget=false;Check(await Until(()=>State()=="Confirmed")&&plc[420]==80,"it is retried and then confirmed");
    plc.Refuse=true;await Edit(c=>c.Sensors.First(x=>x.Id==one.Id).SoftwareHighLimit=8.5);Check(await Until(()=>State()=="NotSent")&&worker.Status(one.Id)!.Message.Contains("refused"),"a refusal from the PLC is shown");
    plc.Refuse=false;Check(await Until(()=>plc[420]==85&&State()=="Confirmed"),"and retried");
    var port=plc.Port;plc.Mute=true;await Edit(c=>c.Sensors.First(x=>x.Id==one.Id).SoftwareHighLimit=9);Check(await Until(()=>State()=="NotSent"),"an offline PLC is shown as not sent");
    Check(Live().SoftwareHighLimit==9,"Watchdog keeps the limit while the PLC is offline");
    plc.Dispose();plc=new FakePlc(port);plc[424]=PlcLimits.SetupMark;plc[420]=110;Check(await Until(()=>plc[420]==90&&State()=="Confirmed",40),"the limit is sent when the PLC comes back");

    // Switches that must stop writing
    var writes=plc.WriteCount;await Edit(c=>c.Settings.Simulation=true);await Until(()=>worker.Status(one.Id)is null);plc[420]=1;await Task.Delay(3000);
    Check(plc.WriteCount==writes&&plc[420]==1,"demonstration mode never writes");await Edit(c=>c.Settings.Simulation=false);Check(await Until(()=>plc[420]==90),"live mode sends again");
    await Edit(c=>c.Sensors.First(x=>x.Id==one.Id).Enabled=false);await Until(()=>worker.Status(one.Id)is null);plc[420]=1;await Task.Delay(3000);Check(plc[420]==1,"a disabled sensor is not sent");await Edit(c=>c.Sensors.First(x=>x.Id==one.Id).Enabled=true);Check(await Until(()=>plc[420]==90),"an enabled sensor is sent again");
    Check((await Call(PlcLimitEndpoints.Save(state,ctl.Id,Input(false)))).Code==200,"sending is turned off");await Until(()=>worker.Status(one.Id)is null);plc[420]=1;await Task.Delay(3000);
    Check(plc[420]==1&&Live().PlcLimitRegister==420,"off means no writes; the register is remembered");
    lock(plc.Writes)Check(plc.Writes.All(w=>w.Address==0x1000+420&&w.Values.Length==4),"no other register was ever written");

    // Settings edited elsewhere
    var cfg=state.Clone();cfg.Controllers[0].SendLimits=true;var copy=JsonSerializer.Deserialize<Controller>(JsonSerializer.Serialize(cfg.Controllers[0]))!;copy.SendLimits=false;copy.Name="Renamed";
    Check(!ControllerEdits.Apply(cfg,copy)&&cfg.Controllers[0].SendLimits&&cfg.Controllers[0].Name=="Renamed","controller setup cannot turn sending on or off");
    copy=JsonSerializer.Deserialize<Controller>(JsonSerializer.Serialize(cfg.Controllers[0]))!;copy.UnitId=9;Check(ControllerEdits.Apply(cfg,copy)&&!cfg.Controllers[0].SendLimits,"pointing a controller at another PLC turns sending off");
    var added=new Controller{SendLimits=true};ControllerEdits.Apply(cfg,added);Check(!added.SendLimits,"a new controller starts with sending off");
   }
   finally{await worker.StopAsync(default);await state.StopAsync(default);}
  }
  finally{plc.Dispose();}

  var manager=new Access.Principal("m","manager",false,Access.Catalog.Select(x=>x.Id).ToHashSet(),true,new HashSet<Guid>());var admin=manager with{Admin=true};
  foreach(var route in new[]{"GET plc-limits","POST plc-limits/{id:guid}","POST plc-limits/{id:guid}/test"})Check(Access.Check(manager,route,null)!=null&&Access.Check(admin,route,null)==null,$"{route} is Administrator only, whatever the user level allows");
  var root=new DirectoryInfo(AppContext.BaseDirectory);while(!File.Exists(Path.Combine(root!.FullName,"src","Watchdog.TM.Web","Program.cs")))root=root.Parent;
  var source=Directory.GetFiles(Path.Combine(root.FullName,"src"),"*.cs",SearchOption.AllDirectories).Where(x=>!x.Contains(Path.DirectorySeparatorChar+"obj"+Path.DirectorySeparatorChar)&&System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(x),@"\.Write(Single|Multiple|File)\w*\(|ReadWriteMultiple")).Select(Path.GetFileName).ToArray();
  Check(source is ["PlcLimits.cs"],"only PlcLimits.cs can write to a PLC");
  string Www(string n)=>File.ReadAllText(Path.Combine(root.FullName,"src","Watchdog.TM.Web","wwwroot",n));
  Check(Www("index.html").Contains("plc-limits.js?v=")&&Www("index.html").Contains("data-page=\"plc-limits\"")&&Www("app.js").Contains("'plc-limits':!!me?.admin"),"the page is in the menu for the Administrator only");
  Check(File.Exists(Path.Combine(root.FullName,"src","Watchdog.TM.Web","wwwroot","help","PLC-alarm-limits.txt")),"the PLC program guide is bundled");
 }
}
