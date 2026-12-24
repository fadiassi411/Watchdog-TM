using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Watchdog.TM;

public sealed record PushMessage(string Title,string Body,int Priority,string Tag);
public sealed record PushInput(string Revision,bool Enabled,string Server,string Topic,string? Token,bool ClearToken);
public sealed record PushSensorInput(string Revision,bool Enabled);

// V4.7.0: mobile push notifications through the ntfy phone app (https://ntfy.sh or the customer's own ntfy server).
public static partial class PushDelivery
{
    // Redirects are refused so the access token can never be forwarded to another server.
    static readonly HttpClient Http=new(new SocketsHttpHandler{AllowAutoRedirect=false,PooledConnectionLifetime=TimeSpan.FromMinutes(5)}){Timeout=TimeSpan.FromSeconds(15)};
    [GeneratedRegex(@"\A[A-Za-z0-9_-]{16,64}\z")] private static partial Regex TopicPattern();

    // On a public server anyone who knows the channel name can read it, so names are random (about 95 bits).
    public static string NewTopic()=>"watchdog-"+RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789",19);
    public static Uri Server(string value)
    {
        if(value.Length>255||!Uri.TryCreate(value,UriKind.Absolute,out var uri)||uri.Scheme is not ("https" or "http")||uri.UserInfo.Length>0||uri.Query.Length>0||uri.Fragment.Length>0)
            throw new ArgumentException("Enter the notification server address, for example https://ntfy.sh.");
        return uri;
    }
    public static void Validate(Settings s)
    {
        var uri=Server(s.PushServer);
        if(!TopicPattern().IsMatch(s.PushTopic))throw new ArgumentException("The channel name needs 16 to 64 letters, numbers, - or _. Use Generate new channel for a private one.");
        if(s.PushToken.Length>0&&uri.Scheme!="https")throw new ArgumentException("An access token needs a server address that starts with https://.");
    }
    public static async Task Send(Settings s,PushMessage m,CancellationToken ct)
    {
        Validate(s);
        using var request=new HttpRequestMessage(HttpMethod.Post,Server(s.PushServer)){Content=JsonContent.Create(new{topic=s.PushTopic,title=m.Title,message=m.Body,priority=m.Priority,tags=new[]{m.Tag}})};
        if(s.PushToken.Length>0)request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",SmtpDelivery.Unprotect(s.PushToken));
        using var response=await Http.SendAsync(request,ct);
        if(!response.IsSuccessStatusCode)throw new HttpRequestException("Notification server refused the message.",null,response.StatusCode);
    }
    public static string SafeError(Exception ex)=>ex switch
    {
        ArgumentException=>ex.Message,
        CryptographicException or FormatException=>"The saved access token cannot be read on this computer. Enter it again.",
        OperationCanceledException=>"The notification server did not answer in time. Check the internet connection.",
        HttpRequestException{StatusCode:HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden}=>"The notification server refused access. Check the channel name and access token.",
        HttpRequestException{StatusCode:HttpStatusCode.TooManyRequests}=>"The notification server's message limit was reached.",
        HttpRequestException{StatusCode:{} code}=>$"The notification server answered with error {(int)code}. Check the server address.",
        _=>"The notification server cannot be reached. Check the internet connection and server address."
    };
}

public sealed class PushNotifications
{
    static readonly TimeSpan Expiry=TimeSpan.FromHours(24);
    readonly Store store;
    public string LastError { get; private set; }="";
    public PushNotifications(Store store){this.store=store;Ensure();}
    public SqliteConnection Open()=>store.Open();
    public void Ensure()=>store.Write(db=>Store.Run(db,"""
        CREATE TABLE IF NOT EXISTS push_alarm_state(sensor TEXT PRIMARY KEY,level TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS push_outbox(id INTEGER PRIMARY KEY,sensor TEXT NOT NULL,kind TEXT NOT NULL,title TEXT NOT NULL,body TEXT NOT NULL,priority INTEGER NOT NULL,tag TEXT NOT NULL,status TEXT NOT NULL,attempts INTEGER NOT NULL DEFAULT 0,next TEXT NOT NULL,error TEXT NOT NULL DEFAULT '',created TEXT NOT NULL);
        """));
    static bool Active(Settings s)=>!s.Simulation&&s.PushEnabled;
    public static bool Eligible(Configuration c,Sensor s)=>Active(c.Settings)&&s.PushEnabled&&s.Enabled&&!s.Retired&&c.Settings.CommissionedSensors.Contains(s.Id)&&c.Controllers.Any(x=>x.Id==s.ControllerId&&x.Enabled&&x.Protocol!=Protocol.Simulation);
    public static string[] GlobalIssues(Configuration c)
    {
        var issues=new List<string>();
        if(c.Settings.Simulation)issues.Add("Demonstration mode: alarms are not pushed until live monitoring is started (Monitoring and license).");
        if(!c.Settings.PushEnabled)issues.Add("'Send alarms to phones' is off.");
        if(c.Settings.PushTopic.Length==0)issues.Add("No channel has been saved yet.");
        else try{PushDelivery.Validate(c.Settings);}catch(ArgumentException ex){issues.Add(ex.Message);}
        return issues.ToArray();
    }
    public static string[] SensorIssues(Configuration c,Sensor s)
    {
        var issues=new List<string>();
        if(s.Retired)issues.Add("Sensor is retired.");
        else if(!s.Enabled)issues.Add("Sensor is disabled.");
        else if(!c.Settings.Simulation&&!c.Settings.CommissionedSensors.Contains(s.Id))issues.Add("Sensor is not in live monitoring (check its controller and temperature register).");
        if(!s.PushEnabled)issues.Add("Switched off for this sensor.");
        if(s.SoftwareHighLimit is null&&s.SoftwareLowLimit is null)issues.Add("No High or Low Alarm limit is set (dashboard).");
        return issues.ToArray();
    }
    public static string Coverage(Sensor s)
    {
        var parts=new List<string>();
        if(s.SoftwareHighLimit is double h)parts.Add($"above {h} °C");
        if(s.SoftwareLowLimit is double l)parts.Add($"below {l} °C");
        return parts.Count==0?"":"Notifies "+string.Join(" or ",parts)+(s.AlarmDelaySeconds>0?$" for {s.AlarmDelaySeconds} s":"")+".";
    }
    public void Reset(Guid? id=null)=>store.Write(db=>
    {
        const string cancel="UPDATE push_outbox SET status='Cancelled',error='Notification configuration changed' WHERE status='Pending'";
        if(id is {} sensor){Store.Run(db,"DELETE FROM push_alarm_state WHERE sensor=$0",sensor.ToString());Store.Run(db,cancel+" AND sensor=$0",sensor.ToString());}
        else{Store.Run(db,"DELETE FROM push_alarm_state");Store.Run(db,cancel);}
        LastError="";
    });
    public void Observe(Configuration c,Sensor s,Reading r,string level)
    {
        if(!Eligible(c,s)||level=="Unavailable")return; // An outage is not a recovery.
        store.Write(db=>
        {
            string old="Normal";
            using(var q=db.CreateCommand()){q.CommandText="SELECT level FROM push_alarm_state WHERE sensor=$id";q.Parameters.AddWithValue("$id",s.Id.ToString());if(q.ExecuteScalar() is string saved)old=saved;}
            if(level==old)return;
            var value=r.Temperature?.ToString("F"+s.Decimals,CultureInfo.InvariantCulture)+" °C";
            string Limit(double? x)=>x?.ToString(CultureInfo.InvariantCulture)+" °C";
            var where=string.Join("\n",new[]{s.Location,c.Settings.Site,r.At.ToLocalTime().ToString("dd MMM yyyy, HH:mm",CultureInfo.InvariantCulture)}.Where(x=>!string.IsNullOrWhiteSpace(x)));
            var m=level switch
            {
                "High"=>new PushMessage($"HIGH temperature: {s.Name}",$"{value}, above the {Limit(s.SoftwareHighLimit)} limit\n{where}",5,"rotating_light"),
                "Low"=>new PushMessage($"LOW temperature: {s.Name}",$"{value}, below the {Limit(s.SoftwareLowLimit)} limit\n{where}",5,"rotating_light"),
                _=>new PushMessage($"{s.Name}: back to normal",$"{value}\n{where}",3,"white_check_mark")
            };
            var kind=level=="Normal"?"Return to normal":level+" temperature";
            Store.Run(db,"INSERT INTO push_outbox(sensor,kind,title,body,priority,tag,status,next,created) VALUES($0,$1,$2,$3,$4,$5,'Pending',$6,$6)",s.Id.ToString(),kind,m.Title,m.Body,m.Priority,m.Tag,Store.Utc(r.At));
            Store.Run(db,"INSERT INTO push_alarm_state(sensor,level) VALUES($0,$1) ON CONFLICT(sensor) DO UPDATE SET level=excluded.level",s.Id.ToString(),level);
        });
    }
    // Sends the oldest waiting push. Later ones wait behind it, so "back to normal" never arrives before its alarm.
    // Returns true when another push may be ready immediately.
    public async Task<bool> ProcessOne(Configuration c,Func<Settings,PushMessage,CancellationToken,Task> send,DateTimeOffset now,CancellationToken ct)
    {
        if(!Active(c.Settings))return false;
        long id;Guid sensorId;PushMessage message;int attempts;DateTimeOffset next,created;
        using(var db=store.Open())
        {
            using var q=db.CreateCommand();q.CommandText="SELECT id,sensor,title,body,priority,tag,attempts,next,created FROM push_outbox WHERE status='Pending' ORDER BY id LIMIT 1";
            using var r=q.ExecuteReader();if(!r.Read())return false;
            id=r.GetInt64(0);sensorId=Guid.Parse(r.GetString(1));message=new(r.GetString(2),r.GetString(3),r.GetInt32(4),r.GetString(5));attempts=r.GetInt32(6);
            next=DateTimeOffset.Parse(r.GetString(7),CultureInfo.InvariantCulture);created=DateTimeOffset.Parse(r.GetString(8),CultureInfo.InvariantCulture);
        }
        void Finish(string status,string error)=>store.Write(db=>Store.Run(db,"UPDATE push_outbox SET status=$0,error=$1 WHERE id=$2 AND status='Pending'",status,error,id));
        var sensor=c.Sensors.FirstOrDefault(x=>x.Id==sensorId);
        if(sensor is null||!Eligible(c,sensor)){Finish("Cancelled","Sensor notifications are switched off");return true;}
        if(now-created>Expiry){Finish("Failed","Could not be delivered within 24 hours. "+LastError);return true;}
        if(next>now)return false;
        try{await send(c.Settings,message,ct);}
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception ex)
        {
            LastError=PushDelivery.SafeError(ex);
            store.Write(db=>Store.Run(db,"UPDATE push_outbox SET attempts=attempts+1,next=$0,error=$1 WHERE id=$2",Store.Utc(now.AddSeconds(Math.Min(120,10*Math.Pow(2,Math.Min(attempts,8))))),LastError,id));
            return false;
        }
        LastError="";
        store.Write(db=>Store.Run(db,"UPDATE push_outbox SET status='Sent',attempts=attempts+1,error='' WHERE id=$0",id));
        return true;
    }
    public object[] History(Func<Guid,bool> visible)
    {
        using var db=store.Open();using var q=db.CreateCommand();q.CommandText="SELECT id,sensor,kind,status,attempts,created,error FROM push_outbox ORDER BY id DESC LIMIT 100";
        using var r=q.ExecuteReader();var list=new List<object>();
        while(r.Read())if(visible(Guid.Parse(r.GetString(1))))list.Add(new{id=r.GetInt64(0),sensor=r.GetString(1),kind=r.GetString(2),status=r.GetString(3),attempts=r.GetInt32(4),created=r.GetString(5),error=r.GetString(6)});
        return list.ToArray();
    }
}

// Separate from the email worker, so a slow or broken mail server never delays a phone notification.
public sealed class PushWorker(ServerState state):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while(!ct.IsCancellationRequested)
        {
            var more=false;
            try
            {
                more=await state.Notifications.Push.ProcessOne(state.Engine.Config,PushDelivery.Send,DateTimeOffset.UtcNow,ct);
                state.PushFault=state.Notifications.Push.LastError is {Length:>0} error?"Phone notifications are not being delivered: "+error:"";
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){return;}
            catch{state.PushFault="Phone notification queue could not be processed. Check server storage.";}
            await Task.Delay(more?200:2000,ct);
        }
    }
}

public static class PushEndpoints
{
    public static void MapPush(this RouteGroupBuilder api)
    {
        api.MapGet("/push",async(ServerState s,HttpContext ctx)=>{await s.Gate.WaitAsync();try{return Results.Ok(View(s,Access.Current(ctx)));}finally{s.Gate.Release();}});
        api.MapPost("/push",(ServerState s,PushInput input,HttpContext ctx)=>Save(s,input,ctx.RequestAborted));
        api.MapPost("/push/test",(ServerState s,HttpContext ctx)=>Test(s,ctx.RequestAborted));
        api.MapPost("/push/sensor/{id:guid}",(Guid id,PushSensorInput input,ServerState s)=>SaveSensor(s,id,input));
    }
    public static object View(ServerState s,Access.Principal who)
    {
        var c=s.Engine.Config;var m=c.Settings;
        return new{revision=s.Revision,enabled=m.PushEnabled,server=m.PushServer,topic=m.PushTopic,suggestedTopic=PushDelivery.NewTopic(),hasToken=m.PushToken.Length>0,fault=s.PushFault,readiness=PushNotifications.GlobalIssues(c),
            sensors=c.Sensors.Where(x=>who.Sees(x.Id)&&!x.Retired).Select(x=>new{id=x.Id,name=x.Name,enabled=x.PushEnabled,issues=PushNotifications.SensorIssues(c,x),coverage=PushNotifications.Coverage(x)}).ToArray(),
            history=s.Notifications.Push.History(who.Sees)};
    }
    public static async Task<IResult> Save(ServerState s,PushInput input,CancellationToken ct)
    {
        await s.Gate.WaitAsync(ct);try
        {
            if(input.Revision!=s.Revision)return Results.Conflict(new{error="Settings changed. Reload this page and retry."});
            var c=s.Clone();var m=c.Settings;var server=(input.Server??"").Trim().TrimEnd('/');
            if(input.Token?.Length>4096)return Results.BadRequest(new{error="Access token is too long."});
            if(input.ClearToken&&!string.IsNullOrEmpty(input.Token))return Results.BadRequest(new{error="Choose either a new access token or clear the saved one."});
            if(m.PushToken.Length>0&&m.PushServer!=server&&string.IsNullOrEmpty(input.Token)&&!input.ClearToken)return Results.BadRequest(new{error="Enter the access token again when changing the server."});
            m.PushEnabled=input.Enabled;m.PushServer=server;m.PushTopic=(input.Topic??"").Trim();
            if(input.ClearToken)m.PushToken="";else if(!string.IsNullOrWhiteSpace(input.Token))m.PushToken=SmtpDelivery.Protect(input.Token.Trim());
            PushDelivery.Validate(m);
            await s.Save(c,"Phone notification settings updated (channel and token omitted from audit)");s.Notifications.Push.Reset();s.PushFault="";
            return Results.Ok(new{message="Phone notification settings saved. Active alarms are checked again on the next reading."});
        }
        catch(ArgumentException ex){return Results.BadRequest(new{error=ex.Message});}finally{s.Gate.Release();}
    }
    public static async Task<IResult> Test(ServerState s,CancellationToken ct)
    {
        var c=s.Engine.Config;
        try{await PushDelivery.Send(c.Settings,new("Watchdog TM test",$"Phone notifications work.\nThis is a test, not a temperature alarm.\n{c.Settings.Site}",5,"white_check_mark"),ct);}
        catch(Exception ex){return Results.BadRequest(new{error=PushDelivery.SafeError(ex)});}
        s.Store.Audit(Actor.Current,"Test phone notification sent");
        return Results.Ok(new{message="Test sent. Every phone subscribed to this channel should ring now."});
    }
    public static async Task<IResult> SaveSensor(ServerState s,Guid id,PushSensorInput input)
    {
        await s.Gate.WaitAsync();try
        {
            if(input.Revision!=s.Revision)return Results.Conflict(new{error="Settings changed. Reload this page and retry."});
            var c=s.Clone();var sensor=c.Sensors.FirstOrDefault(x=>x.Id==id);if(sensor is null)return Results.NotFound();
            sensor.PushEnabled=input.Enabled;
            await s.Save(c,$"Phone notifications {(input.Enabled?"enabled":"disabled")} for sensor {id}");s.Notifications.Push.Reset(id);
            return Results.Ok(new{message="Saved."});
        }
        finally{s.Gate.Release();}
    }
}
