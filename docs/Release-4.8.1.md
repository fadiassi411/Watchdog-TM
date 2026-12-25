# Watchdog TM V4.8.1

V4.8.1 makes the Excel exports easier to read. Database, configuration, users, levels, passwords, license and history are kept.

Earlier releases remain available unchanged on GitHub (V4.8.0, V4.7.0, V4.6.0 and older). See [Rollback](https://github.com/fadiassi411/Watchdog-TM/blob/v4.8.1/docs/Rollback.md).

## Excel exports

- The **Timezone**, **UTC timestamp** and **UTC offset** columns are removed. **Date** and **Time** use the server's local time.
- Temperatures above the High Alarm limit are marked **red**. Temperatures below the Low Alarm limit are marked **yellow**. A temperature exactly at a limit is not marked, as on the dashboard.
- **PLC history and combined trends → Export Excel** has the same colours, and local Date and Time columns instead of one UTC column. The CSV export is unchanged and still uses UTC.

## Good to know

- Colours use the alarm limits set **at the time of the export**. Watchdog does not store the limits that applied to old readings. Alarm delay and hysteresis are not used, so a short excursion that did not raise an alarm is also marked.
- Invalid readings stay blank and are not marked.
- When clocks go back in autumn, one local hour occurs twice. Use the CSV export if you need to tell those readings apart.

## Upgrade

1. Download a database backup from **Backup and restore**.
2. Run `Watchdog-TM-Server-4.8.1-Setup.exe` as administrator, then press Ctrl+F5 in the browser.
