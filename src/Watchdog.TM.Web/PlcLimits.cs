using System.Collections.Concurrent;
using System.Globalization;
using NModbus;
using Watchdog.TM;

// V4.8.0: sends the High / Low alarm limits to a Delta DVP PLC so the PLC can act on them by itself.
// This is the only code that writes to a PLC. It is off by default, set by the Administrator per controller,
// and can write only the first four registers of a sensor's block inside D408-D599:
//   +0 high limit, +1 low limit, +2 high alarm on/off, +3 low alarm on/off, +4 setup mark (read only).
// The PLC program writes the setup mark. Without it nothing is written, so a PLC that does not have the
// limit program can never have other registers overwritten.
public static class PlcLimits
{
    public const int FirstRegister=408, LastRegister=599, BlockWords=5, WrittenWords=4;
    public const ushort SetupMark=17493;
    // Sent for a limit that is off, so a comparison cannot become true even if the PLC ignores the on/off word.
    public const short HighOff=short.MaxValue, LowOff=short.MinValue;

    public static ushort Address(int register)=>PlcHistoryTemplates.DvpD(register);
    static string Text(double value)=>value.ToString("0.######",CultureInfo.InvariantCulture);

    // The PLC compares its raw value with ">" and "<", like Watchdog. Rounding the high limit down and the low
    // limit up keeps the result identical when a limit falls between two raw values.
    public static short Raw(Sensor s,double limit,bool high)
    {
        var value=Math.Round((limit-s.Offset)/s.Multiplier,6);value=high?Math.Floor(value):Math.Ceiling(value);
        if(!double.IsFinite(value)||value<=short.MinValue||value>=short.MaxValue)throw new ArgumentException($"{s.Name}: the limit {Text(limit)} °C is too large to send to the PLC.");
        return (short)value;
    }
    public static ushort[] Words(Sensor s)
    {
        var high=s.SoftwareHighLimit is double h?Raw(s,h,true):HighOff;var low=s.SoftwareLowLimit is double l?Raw(s,l,false):LowOff;
        return [unchecked((ushort)high),unchecked((ushort)low),(ushort)(s.SoftwareHighLimit is null?0:1),(ushort)(s.SoftwareLowLimit is not null&&s.PlcLowAlarm?1:0)];
    }
    public static string Describe(Sensor s)=>$"High {(s.SoftwareHighLimit is double h?Text(h)+" °C":"off")}, Low {(s.SoftwareLowLimit is double l&&s.PlcLowAlarm?Text(l)+" °C":"off")}";

    public static string Connection(Controller c)=>c.Protocol switch
    {
        Protocol.TCP=>$"TCP {c.Host.Trim().ToUpperInvariant()}:{c.TcpPort}/{c.UnitId}",
        Protocol.RTU=>$"RTU {c.ComPort.Trim().ToUpperInvariant()}/{c.UnitId}",
        _=>"SIMULATION "+c.Id
    };
    public static bool Eligible(Configuration c,Controller plc,Sensor s)=>!c.Settings.Simulation&&plc.Enabled&&plc.SendLimits&&plc.Protocol!=Protocol.Simulation&&
        s.ControllerId==plc.Id&&s.PlcLimitRegister is not null&&s.Enabled&&!s.Retired&&c.Settings.CommissionedSensors.Contains(s.Id);

    public static void Validate(Configuration c)
    {
        static void Need(bool ok,string message){if(!ok)throw new ArgumentException(message);}
        foreach(var plc in c.Controllers.Where(x=>x.SendLimits))
        {
            Need(plc.Protocol!=Protocol.Simulation,$"{plc.Name}: sending alarm limits requires a real PLC.");
            foreach(var s in c.Sensors.Where(x=>x.ControllerId==plc.Id&&x.PlcLimitRegister is not null&&!x.Retired))
            {
                Need(s.Format==ValueFormat.Int16&&s.Multiplier>0,$"{s.Name}: alarm limits can be sent only for a signed 16-bit temperature with a positive multiplier. Clear its register on the \"Alarm limits to PLC\" page first.");
                Words(s);
            }
        }
        var blocks=c.Sensors.Where(x=>x.PlcLimitRegister is not null).Select(s=>(Sensor:s,First:s.PlcLimitRegister!.Value,Plc:c.Controllers.FirstOrDefault(x=>x.Id==s.ControllerId))).Where(x=>x.Plc is not null).ToArray();
        foreach(var b in blocks)
        {
            Need(b.First>=FirstRegister&&b.First+BlockWords-1<=LastRegister,$"{b.Sensor.Name}: the first register must be from D{FirstRegister} to D{LastRegister-BlockWords+1}. Each sensor uses {BlockWords} registers.");
            int from=Address(b.First),to=from+BlockWords-1;
            var other=blocks.FirstOrDefault(x=>x.Sensor.Id!=b.Sensor.Id&&Connection(x.Plc!)==Connection(b.Plc!)&&Math.Abs(x.First-b.First)<BlockWords);
            Need(other.Sensor is null,$"{b.Sensor.Name} and {other.Sensor?.Name} use the same registers. Leave {BlockWords} registers for each sensor, for example D420, D425, D430.");
            foreach(var s in c.Sensors.Where(x=>x.ControllerId==b.Plc!.Id&&x.TemperatureOffset is not null))
                Need(s.TemperatureOffset+(s.Format is ValueFormat.Int16 or ValueFormat.UInt16?0:1)<from||s.TemperatureOffset>to,$"{b.Sensor.Name}: D{b.First} to D{b.First+BlockWords-1} includes the temperature register of {s.Name}.");
            var h=b.Plc!.History;if(!h.Enabled)continue;
            var used=h.Segments.Select(x=>(Start:(int)x.Address,Length:x.RecordCount*h.RecordWords)).ToList();
            if(h.HeaderAddress is {} header)used.Add((header,h.HeaderWords));
            if(h.Segments.Count==0&&h.BufferAddress is {} buffer)used.Add((buffer,h.Capacity*h.RecordWords));
            Need(used.All(x=>to<x.Start||from>=x.Start+x.Length),$"{b.Sensor.Name}: these registers are used by the PLC history.");
        }
    }
}

public sealed class PlcLimitsNotReadyException(string message):Exception(message);
public sealed record PlcLimitStatus(string State,string Message,DateTimeOffset? ConfirmedAt);

public sealed class PlcLimitWorker(ServerState server):BackgroundService
{
    // The PLC is read again at this interval, after a reconnection and after every settings change.
    public int RecheckSeconds {get;init;}=300;
    public int RetrySeconds {get;init;}=30;
    readonly ConcurrentDictionary<Guid,PlcLimitStatus> status=new();
    public PlcLimitStatus? Status(Guid sensor)=>status.GetValueOrDefault(sensor);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var tasks=new Dictionary<Guid,Task>();
        try
        {
            while(!ct.IsCancellationRequested)
            {
                foreach(var c in server.Engine.Config.Controllers)if(!tasks.TryGetValue(c.Id,out var running)||running.IsCompleted)tasks[c.Id]=Task.Run(()=>Loop(c.Id,ct),ct);
                foreach(var id in status.Keys)if(!server.Engine.Config.Sensors.Any(x=>x.Id==id))status.TryRemove(id,out _);
                await Task.Delay(1000,ct);
            }
        }
        catch(OperationCanceledException)when(ct.IsCancellationRequested){}
        finally{try{await Task.WhenAll(tasks.Values);}catch(OperationCanceledException){}}
    }

    async Task Loop(Guid id,CancellationToken ct)
    {
        // Monotonic time: a wrong or corrected Windows clock must not delay a limit.
        var next=new Dictionary<Guid,(string Signature,long Due)>();var prior="";
        while(!ct.IsCancellationRequested)
        {
            try
            {
                var config=server.Engine.Config;var plc=config.Controllers.FirstOrDefault(x=>x.Id==id);if(plc is null)return;
                var link=server.Engine.States.GetValueOrDefault(id)?.Status??"";if(link=="Connected"&&prior!="Connected")next.Clear();prior=link;
                string? broken=null;
                foreach(var s in config.Sensors.Where(x=>x.ControllerId==id))
                {
                    if(!PlcLimits.Eligible(config,plc,s)){status.TryRemove(s.Id,out _);next.Remove(s.Id);continue;}
                    var words=PlcLimits.Words(s);var signature=PlcLimits.Connection(plc)+"|"+s.PlcLimitRegister+"|"+string.Join(",",words);
                    var changed=!next.TryGetValue(s.Id,out var n)||n.Signature!=signature;
                    if(!changed&&Environment.TickCount64<n.Due)continue;
                    var confirmedAt=changed?null:status.GetValueOrDefault(s.Id)?.ConfirmedAt;
                    if(changed)status[s.Id]=new("Sending","Sending to the PLC.",null);
                    try
                    {
                        // One failed connection is enough: do not hold a shared line for every sensor.
                        if(broken is not null)throw new IOException(broken);
                        var wrote=await Sync(config,plc,s,words,ct);
                        if(wrote is null){next.Remove(s.Id);continue;} // settings changed meanwhile
                        status[s.Id]=new("Confirmed",PlcLimits.Describe(s),DateTimeOffset.UtcNow);next[s.Id]=(signature,Environment.TickCount64+RecheckSeconds*1000L);
                        if(wrote==true)server.Store.Audit("System",$"Alarm limits written to {plc.Name}, {s.Name}: {PlcLimits.Describe(s)} (D{s.PlcLimitRegister}-D{s.PlcLimitRegister+PlcLimits.WrittenWords-1} = {string.Join(", ",words.Select(x=>unchecked((short)x)))}). Read back and confirmed.");
                    }
                    catch(OperationCanceledException)when(ct.IsCancellationRequested){return;}
                    catch(Exception ex)
                    {
                        var notReady=ex is PlcLimitsNotReadyException;
                        if(!notReady&&ex is not SlaveException)broken=ex.GetBaseException().Message;
                        status[s.Id]=new(notReady?"NotReady":"NotSent",notReady?ex.Message:ex is SlaveException?"The PLC refused the registers: "+ex.Message.Split('\n')[0].Trim():"The PLC did not confirm: "+ex.GetBaseException().Message,confirmedAt);
                        next[s.Id]=(signature,Environment.TickCount64+RetrySeconds*1000L);
                    }
                }
            }
            catch(Exception)when(!ct.IsCancellationRequested){} // retried on the next pass
            await Task.Delay(1000,ct);
        }
    }

    // True: written and read back. False: the PLC already had these values. Null: settings changed, nothing written.
    async Task<bool?> Sync(Configuration config,Controller plc,Sensor s,ushort[] words,CancellationToken ct)
    {
        var address=PlcLimits.Address(s.PlcLimitRegister!.Value);
        return await server.Engine.Transport.Session<bool?>(plc,m=>
        {
            var now=m.ReadHoldingRegisters(plc.UnitId,address,PlcLimits.BlockWords);
            CheckMark(s.PlcLimitRegister.Value,now);
            if(now.Take(PlcLimits.WrittenWords).SequenceEqual(words))return false;
            if(!ReferenceEquals(config,server.Engine.Config))return null;
            m.WriteMultipleRegisters(plc.UnitId,address,words);
            var back=m.ReadHoldingRegisters(plc.UnitId,address,PlcLimits.WrittenWords);
            if(!back.SequenceEqual(words))throw new IOException("the values read back are different. Check that the PLC program or an operator panel does not change them.");
            return true;
        },ct);
    }
    public static void CheckMark(int register,ushort[] block)
    {
        if(block.Length!=PlcLimits.BlockWords||block[^1]!=PlcLimits.SetupMark)
            throw new PlcLimitsNotReadyException($"The PLC program is not ready: D{register+PlcLimits.BlockWords-1} is {block.LastOrDefault()}, expected {PlcLimits.SetupMark}. Nothing was written.");
    }
}

public record PlcLimitSensorInput(Guid Id,int? Register,bool LowAlarm);
public record PlcLimitInput(string Revision,bool Enabled,PlcLimitSensorInput[] Sensors);
public static class PlcLimitEndpoints
{
    public static void MapPlcLimits(this RouteGroupBuilder api)
    {
        api.MapGet("/plc-limits",async(ServerState s,PlcLimitWorker w)=>{await s.Gate.WaitAsync();try{return Results.Ok(View(s,w));}finally{s.Gate.Release();}});
        api.MapPost("/plc-limits/{id:guid}",(Guid id,PlcLimitInput input,ServerState s)=>Save(s,id,input));
        api.MapPost("/plc-limits/{id:guid}/test",(Guid id,PlcLimitInput input,ServerState s,HttpContext ctx)=>Test(s,id,input,ctx.RequestAborted));
    }
    public static object View(ServerState s,PlcLimitWorker w)
    {
        var c=s.Engine.Config;
        return new{revision=s.Revision,simulation=c.Settings.Simulation,firstRegister=PlcLimits.FirstRegister,lastRegister=PlcLimits.LastRegister-PlcLimits.BlockWords+1,mark=PlcLimits.SetupMark,
            controllers=c.Controllers.Where(x=>x.Protocol!=Protocol.Simulation).Select(p=>new{id=p.Id,name=p.Name,active=p.Enabled,enabled=p.SendLimits,
                sensors=c.Sensors.Where(x=>x.ControllerId==p.Id&&!x.Retired).Select(x=>new{id=x.Id,name=x.Name,register=x.PlcLimitRegister,lowAlarm=x.PlcLowAlarm,high=x.SoftwareHighLimit,low=x.SoftwareLowLimit,status=w.Status(x.Id)}).ToArray()}).ToArray()};
    }
    // Applies the page's values to a copy of the settings; the caller decides whether to save it.
    static IResult? Apply(Configuration c,Guid id,PlcLimitInput input)
    {
        var plc=c.Controllers.FirstOrDefault(x=>x.Id==id);if(plc is null)return Results.NotFound();
        foreach(var row in input.Sensors??[])
        {
            var sensor=c.Sensors.FirstOrDefault(x=>x.Id==row.Id&&x.ControllerId==id);
            if(sensor is null)return Results.BadRequest(new{error="A sensor was moved or deleted. Reload this page and retry."});
            sensor.PlcLimitRegister=row.Register;sensor.PlcLowAlarm=row.LowAlarm;
        }
        plc.SendLimits=input.Enabled;
        if(input.Enabled&&!c.Sensors.Any(x=>x.ControllerId==id&&!x.Retired&&x.PlcLimitRegister is not null))return Results.BadRequest(new{error="Enter the first register for at least one sensor."});
        return null;
    }
    public static async Task<IResult> Save(ServerState s,Guid id,PlcLimitInput input)
    {
        await s.Gate.WaitAsync();try
        {
            if(input.Revision!=s.Revision)return Results.Conflict(new{error="Settings changed. Reload this page and retry."});
            var c=s.Clone();if(Apply(c,id,input) is {} problem)return problem;
            var map=string.Join(", ",c.Sensors.Where(x=>x.ControllerId==id&&x.PlcLimitRegister is not null).Select(x=>$"{x.Name} D{x.PlcLimitRegister}{(x.PlcLowAlarm?" with low alarm":"")}"));
            await s.Save(c,$"Sending alarm limits to {c.Controllers.First(x=>x.Id==id).Name} {(input.Enabled?"turned on":"turned off")}: {(map==""?"no sensors":map)}");
            return Results.Ok(new{message=input.Enabled?"Saved. Watchdog now sends the limits to this PLC.":"Saved. Watchdog no longer sends limits. The PLC keeps the last values it received."});
        }
        catch(ArgumentException ex){return Results.BadRequest(new{error=ex.Message});}finally{s.Gate.Release();}
    }
    // Reads only. Uses the registers typed on the page, so they can be checked before sending is turned on.
    public static async Task<IResult> Test(ServerState s,Guid id,PlcLimitInput input,CancellationToken ct)
    {
        var c=s.Clone();
        try
        {
            if(Apply(c,id,input with{Enabled=true}) is {} problem)return problem;
            PlcLimits.Validate(c);
        }
        catch(ArgumentException ex){return Results.BadRequest(new{error=ex.Message});}
        var plc=c.Controllers.First(x=>x.Id==id);var rows=new List<object>();
        foreach(var x in c.Sensors.Where(x=>x.ControllerId==id&&!x.Retired&&x.PlcLimitRegister is not null))
        {
            ushort[] block;
            try{block=await s.Engine.Transport.Session(plc,m=>m.ReadHoldingRegisters(plc.UnitId,PlcLimits.Address(x.PlcLimitRegister!.Value),PlcLimits.BlockWords),ct);}
            catch(Exception ex)when(ex is not OperationCanceledException||!ct.IsCancellationRequested){return Results.BadRequest(new{error="The PLC could not be read: "+ex.GetBaseException().Message.Split('\n')[0].Trim()});}
            string problemText="";try{PlcLimitWorker.CheckMark(x.PlcLimitRegister!.Value,block);}catch(PlcLimitsNotReadyException ex){problemText=ex.Message;}
            rows.Add(new{id=x.Id,name=x.Name,register=x.PlcLimitRegister,ready=problemText=="",problem=problemText,values=block.Select(v=>(int)unchecked((short)v)).ToArray()});
        }
        return Results.Ok(new{rows});
    }
}
