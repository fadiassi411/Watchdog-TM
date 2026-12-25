using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Watchdog.TM;

// V4.7.0: mobile push notifications through ntfy. A fake local ntfy server is used; nothing reaches the internet.
public static class Release470Tests
{
 public static async Task Run()
 {
  void Check(bool ok,string name){if(!ok)throw new Exception("FAIL 4.7.0 "+name);Console.WriteLine("PASS 4.7.0 "+name);}
  bool Throws(Action a){try{a();return false;}catch(ArgumentException){return true;}}
  const string Topic="watchdog-test-abcdefgh2345";

  // Settings
  Settings Valid()=>new(){PushEnabled=true,PushTopic=Topic};
  Check(!new Settings().PushEnabled&&new Settings().PushServer=="https://ntfy.sh"&&new Sensor().PushEnabled,"push is off by default; once on, every sensor is included");
  PushDelivery.Validate(Valid());
  foreach(var bad in new[]{"","short","has space in the topic name","slash/in/the/topic/name",new string('a',65)}){var s=Valid();s.PushTopic=bad;Check(Throws(()=>PushDelivery.Validate(s)),$"channel '{(bad.Length>30?"65 characters":bad)}' is refused");}
  foreach(var bad in new[]{"","ntfy.sh","ftp://ntfy.sh","https://user:pass@ntfy.sh","https://ntfy.sh/?x=1"}){var s=Valid();s.PushServer=bad;Check(Throws(()=>PushDelivery.Validate(s)),$"server '{bad}' is refused");}
  {var s=Valid();s.PushServer="http://192.168.1.5";PushDelivery.Validate(s);s.PushToken="x";Check(Throws(()=>PushDelivery.Validate(s)),"an access token is never sent without HTTPS");}
  var a=PushDelivery.NewTopic();Check(a!=PushDelivery.NewTopic()&&a.Length>=25,"generated channel names are long and random");{var s=Valid();s.PushTopic=a;PushDelivery.Validate(s);}

  // Queue behaviour with a controlled clock
  var c=new Configuration();c.Settings=Valid();c.Settings.Simulation=false;c.Settings.Site="Test pharmacy";
  var plc=new Controller{Protocol=Protocol.TCP,Name="F2A",PollSeconds=5};c.Controllers.Add(plc);
  var fridge=new Sensor{ControllerId=plc.Id,Name="Fridge 01",Location="Store room",TemperatureOffset=1,Decimals=1,SoftwareHighLimit=8,SoftwareLowLimit=2};c.Sensors.Add(fridge);LiveMonitoring.Apply(c);
  var dir=Path.Combine(Path.GetTempPath(),"tm-push-"+Guid.NewGuid());Directory.CreateDirectory(dir);
  var n=new AlarmNotifications(new Store(Path.Combine(dir,"q.db")));
  var now=new DateTimeOffset(2026,12,24,0,0,0,TimeSpan.Zero);var sent=new List<PushMessage>();Exception? fail=null;
  Task Send(Settings _,PushMessage m,CancellationToken ct){if(fail!=null)throw fail;sent.Add(m);return Task.CompletedTask;}
  void Read(double? t,string quality="VALID"){now=now.AddSeconds(5);n.Observe(c,fridge,new(now,t,null,null,null,false,quality));}
  async Task Pump(int times=6){for(int i=0;i<times;i++)await n.Push.ProcessOne(c,Send,now,default);}
  int MailRows(){using var db=n.Push.Open();using var q=db.CreateCommand();q.CommandText="SELECT COUNT(*) FROM mail_outbox";return Convert.ToInt32(q.ExecuteScalar());}

  Read(5);await Pump();Check(sent.Count==0,"no push inside the limits");
  Read(9.2);Read(9.3);Read(9.4);await Pump();
  Check(sent.Count==1&&sent[0].Priority==5&&sent[0].Title.Contains("HIGH")&&sent[0].Title.Contains("Fridge 01")&&sent[0].Body.Contains("9.2")&&sent[0].Body.Contains("8")&&sent[0].Body.Contains("Test pharmacy")&&sent[0].Body.Contains("Store room"),"one urgent push per high alarm with sensor, temperature, limit and place");
  Check(MailRows()==0,"push works while email is switched off");
  Read(null,"OFFLINE");await Pump();Check(sent.Count==1,"a lost connection is not reported as back to normal");
  Read(5);await Pump();Check(sent.Count==2&&sent[1].Title.Contains("back to normal")&&sent[1].Priority==3,"push on return to normal");
  Read(1);await Pump();Check(sent.Count==3&&sent[2].Title.Contains("LOW")&&sent[2].Priority==5&&sent[2].Body.Contains("below"),"urgent push for a low alarm");
  Read(5);await Pump();

  // Internet outage: nothing is lost, and the order is kept
  sent.Clear();fail=new HttpRequestException("offline");Read(9);await Pump();Read(5);await Pump();
  Check(sent.Count==0&&n.Push.LastError.Length>0,"a failed push is reported");
  for(int i=0;i<40;i++){now=now.AddMinutes(5);await Pump(1);}
  fail=null;now=now.AddMinutes(3);await Pump();
  Check(sent.Count==2&&sent[0].Title.Contains("HIGH")&&sent[1].Title.Contains("back to normal"),"after a 3 hour outage both pushes arrive in the right order");
  Check(n.Push.LastError=="","the fault clears after a successful push");
  sent.Clear();fail=new HttpRequestException("offline");Read(9);await Pump();now=now.AddHours(25);fail=null;await Pump();
  Check(sent.Count==0&&JsonSerializer.Serialize(n.Push.History(_=>true)).Contains("Failed"),"a push older than 24 hours is marked failed instead of sent");
  Read(5);await Pump();

  // Switches
  sent.Clear();fridge.PushEnabled=false;Read(9);await Pump();Check(sent.Count==0,"a sensor can be left out");
  fridge.PushEnabled=true;Read(9);await Pump();Check(sent.Count==1,"switching it on during an alarm pushes that alarm");
  n.Reset();Read(9.1);await Pump();Check(sent.Count==1,"saving email settings does not repeat the push");
  Read(5);await Pump();sent.Clear();
  c.Settings.Simulation=true;Read(9);await Pump();Check(sent.Count==0,"demonstration mode never pushes");c.Settings.Simulation=false;
  c.Settings.PushEnabled=false;Read(9.1);await Pump();Check(sent.Count==0,"global switch off stops push");c.Settings.PushEnabled=true;

  // Readiness
  Check(PushNotifications.SensorIssues(c,fridge).Length==0&&PushNotifications.GlobalIssues(c).Length==0,"complete configuration is ready");
  fridge.SoftwareHighLimit=null;fridge.SoftwareLowLimit=null;Check(PushNotifications.SensorIssues(c,fridge).Any(x=>x.Contains("limit")),"a sensor without limits is reported as not ready");

  // Real HTTP to a fake ntfy server, through the same state and worker as the Windows service
  int port;{var l=new System.Net.Sockets.TcpListener(IPAddress.Loopback,0);l.Start();port=((IPEndPoint)l.LocalEndpoint).Port;l.Stop();}
  using var http=new HttpListener();http.Prefixes.Add($"http://localhost:{port}/");http.Start();
  var got=new List<JsonElement>();int status=200;
  _=Task.Run(async()=>{while(http.IsListening){HttpListenerContext x;try{x=await http.GetContextAsync();}catch{return;}var body=await new StreamReader(x.Request.InputStream,Encoding.UTF8).ReadToEndAsync();if(status==200)lock(got)got.Add(JsonDocument.Parse(body).RootElement.Clone());x.Response.StatusCode=status;if(status==302)x.Response.RedirectLocation=$"http://localhost:{port}/elsewhere";x.Response.Close();}});
  var path=Path.Combine(dir,"state");Directory.CreateDirectory(path);
  var live=new Configuration();live.Settings.Simulation=false;live.Settings.Site="Pharmacy";live.Controllers.Add(plc);
  var s2=new Sensor{ControllerId=plc.Id,Name="Fridge é 02",TemperatureOffset=2,Decimals=1,SoftwareHighLimit=8};live.Sensors.Add(s2);
  new Store(Path.Combine(path,"watchdog.db")).Save(live,"Test","fixture");
  var state=new ServerState(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Storage:DataDirectory",path}}).Build());
  async Task<(int Code,string Text)> Call(Task<IResult> t){var r=await t;return ((r as IStatusCodeHttpResult)?.StatusCode??200,JsonSerializer.Serialize((r as IValueHttpResult)?.Value,new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));}
  PushInput Input(bool on=true,string? topic=null,string? token=null,bool clear=false,string? server=null,string? rev=null)=>new(rev??state.Revision,on,server??$"http://localhost:{port}",topic??Topic,token,clear);

  Check((await Call(PushEndpoints.Test(state,default))).Code==400&&got.Count==0,"test before setup explains what is missing");
  Check((await Call(PushEndpoints.Save(state,Input(rev:"stale"),default))).Code==409,"stale revision is refused");
  Check((await Call(PushEndpoints.Save(state,Input(topic:"short"),default))).Code==400&&!state.Engine.Config.Settings.PushEnabled,"invalid settings are not saved");
  Check((await Call(PushEndpoints.Save(state,Input(),default))).Code==200&&state.Engine.Config.Settings.PushEnabled,"settings are saved");
  Check((await Call(PushEndpoints.Test(state,default))).Code==200&&got.Count==1&&got[0].GetProperty("topic").GetString()==Topic&&got[0].GetProperty("title").GetString()!.Contains("test",StringComparison.OrdinalIgnoreCase),"test notification reaches the server");
  status=403;Check((await Call(PushEndpoints.Test(state,default))) is (400,var denied)&&denied.Contains("token"),"a refused sign-in explains the access token");
  status=302;Check((await Call(PushEndpoints.Test(state,default))).Code==400,"a redirect is not followed or counted as sent");status=200;
  Check((await Call(PushEndpoints.Save(state,Input(server:"https://push.example.test",token:"tk_secret"),default))).Code==200&&state.Engine.Config.Settings.PushToken.Length>0&&!state.Engine.Config.Settings.PushToken.Contains("tk_secret"),"the access token is stored encrypted");
  Check((await Call(PushEndpoints.Save(state,Input(server:"https://other.example.test"),default))).Code==400,"changing the server asks for the access token again");
  Check((await Call(PushEndpoints.Save(state,Input(clear:true),default))).Code==200&&state.Engine.Config.Settings.PushToken=="","the access token can be cleared");
  var admin=new Access.Principal(Access.AdminId,"Administrator",true,new HashSet<string>(),true,new HashSet<Guid>());
  var view=JsonSerializer.Serialize(PushEndpoints.View(state,admin));Check(view.Contains(Topic)&&!view.Contains("tk_secret")&&view.Contains("\"hasToken\":false"),"the page never receives the access token");
  Check(!state.Store.Audits().Any(x=>x.Contains(Topic)||x.Contains("tk_secret")),"audit history never contains the channel or token");

  var worker=new PushWorker(state);await worker.StartAsync(default);
  try
  {
   got.Clear();var at=DateTimeOffset.UtcNow;state.Notifications.Observe(state.Engine.Config,state.Engine.Config.Sensors[0],new(at,9.5,null,null,null,false,"VALID"));
   for(int i=0;i<100;i++){lock(got)if(got.Count>0)break;await Task.Delay(100);}
   Check(got.Count==1&&got[0].GetProperty("priority").GetInt32()==5&&got[0].GetProperty("title").GetString()!.Contains("Fridge é 02"),"a live high alarm is pushed by the background worker");
  }
  finally{await worker.StopAsync(default);http.Stop();}
  Check((await Call(PushEndpoints.SaveSensor(state,s2.Id,new(state.Revision,false)))).Code==200&&!state.Engine.Config.Sensors[0].PushEnabled,"a sensor can be switched off from the page");

  var viewer=new Access.Principal("v","viewer",false,new HashSet<string>{Access.Trends},true,new HashSet<Guid>());
  foreach(var route in new[]{"GET push","POST push","POST push/test","POST push/sensor/{id:guid}"})Check(Access.Check(viewer,route,null)!=null&&Access.ListedRoutes.Contains(route),$"{route} needs permission");

  var root=new DirectoryInfo(AppContext.BaseDirectory);while(!File.Exists(Path.Combine(root!.FullName,"src","Watchdog.TM.Web","Program.cs")))root=root.Parent;
  string Www(string f)=>File.ReadAllText(Path.Combine(root.FullName,"src","Watchdog.TM.Web","wwwroot",f));
  Check(Www("index.html").Contains("push.js")&&Www("index.html").Contains("href=\"#push\"")&&Www("app.js").Contains("push:can('email')"),"the page is in the menu for permitted users");
  Check(Www("app.js").Contains("['#plc-history','#smtp','#push','#plc-limits'].includes(location.hash)"),"the shared click handler does not re-enable a test button while it is sending");
 }
}
