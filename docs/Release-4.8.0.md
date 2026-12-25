# Watchdog TM V4.8.0

V4.8.0 can send the High and Low alarm limits to a Delta DVP PLC, so the PLC can start its dialler or buzzer by itself, even when the Watchdog computer is off. **It is off by default.** Database, configuration, users, levels, passwords, license and history are kept.

Earlier releases remain available unchanged on GitHub (V4.7.0, V4.6.0, V4.5.1 and older). See [Rollback](https://github.com/fadiassi411/Watchdog-TM/blob/v4.8.0/docs/Rollback.md).

## The PLC program must be changed first

Each sensor needs 5 registers between D408 and D599, for example D420 to D424, and a few new networks in the dialler program. The full list is in the [PLC program guide](https://github.com/fadiassi411/Watchdog-TM/blob/v4.8.0/src/Watchdog.TM.Web/wwwroot/help/PLC-alarm-limits.txt), also under **Help** in Watchdog.

| Register | Meaning | Written by |
|---|---|---|
| +0 | High limit (raw value, 110 = 11.0 °C) | Watchdog |
| +1 | Low limit | Watchdog |
| +2 | High alarm on/off | Watchdog |
| +3 | Low alarm on/off | Watchdog |
| +4 | Setup mark 17493 | PLC program |

## Turn it on

1. As Administrator, open **Settings → Alarm limits to PLC**.
2. Enter the first register for each sensor, for example 420.
3. Select **Check PLC registers**. This only reads; the result must be **Ready**.
4. Tick **Send alarm limits to this PLC** and save. The status changes to **PLC confirmed**.

After that, a limit saved on the dashboard is sent to the PLC, read back and confirmed. The dashboard shows **PLC confirmed** or **Not sent to PLC** with the reason.

## Safety

- Only the Administrator can turn sending on or set the registers. Users who may change alarm limits then also change the limits in the PLC.
- Watchdog reads the setup mark before every write. If it is missing, nothing is written.
- Only the first four registers of a sensor's block can be written, and only between D408 and D599. The PLC history and temperature registers are never written.
- Watchdog writes only when the PLC has different values. Every write is recorded in the audit history.
- If the PLC is offline, Watchdog keeps the limits and sends them when it reconnects.
- Nothing is written in demonstration mode or for a disabled sensor. The PLC keeps the last limits it received.
- Changing a controller's connection, moving a sensor to another register, or restoring a backup stops sending until the Administrator sets it up again.

## Good to know

- A High Alarm set to **Off** in Watchdog also turns off the high alarm in the PLC, so its dialler will not call.
- Alarm delay and hysteresis are not sent. The PLC uses its own timer.
- Change limits only in Watchdog. It checks the PLC every 5 minutes and replaces values changed on an operator panel.
- Test one PLC with the dialler disconnected before using it on the others.

## Upgrade

1. Download a database backup from **Backup and restore**.
2. Run `Watchdog-TM-Server-4.8.0-Setup.exe` as administrator, then press Ctrl+F5 in the browser.
