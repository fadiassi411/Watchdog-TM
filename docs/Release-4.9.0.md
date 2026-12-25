# Watchdog TM V4.9.0

V4.9.0 adds a PDF temperature report. Database, configuration, users, levels, passwords, license and history are kept. PLC communication, alarms and notifications are unchanged; no PLC program change is needed.

Earlier releases remain available unchanged on GitHub (V4.8.1, V4.8.0, V4.7.0 and older). See [Rollback](https://github.com/fadiassi411/Watchdog-TM/blob/v4.9.0/docs/Rollback.md).

## PDF report

Open **Trends and export**, choose the sensor and period, then select **Export PDF**.

- **Page 1:** sensor, controller, limits, lowest, average and highest temperature, a trend chart of the selected period, and a wheel with the percentage of normal, high and low readings.
- **Next pages:** the same columns as Excel, with high temperatures red and low temperatures yellow.
- Choose **Summary and all readings** or **Summary only (1 page)**.
- Users need the existing **export** permission and access to the sensor, as for Excel.

## Good to know

- Percentages count readings, not alarms or minutes. Offline and invalid readings are not counted; the report shows how many there were.
- Colours, limits and percentages use the alarm limits set **when the report is created**. A sensor without any limit has no percentages.
- A period can be up to 31 days. A report with all readings can hold 20,000 readings, about 436 pages; Watchdog refuses larger ones and suggests **Summary only**, a shorter period or Excel. Summary only has no such limit.
- Dates and times are the server's local time.
- Demonstration readings are now coloured like real ones in Excel and PDF. The PDF states clearly that it includes demonstration readings.

## Upgrade

1. Download a database backup from **Backup and restore**.
2. Run `Watchdog-TM-Server-4.9.0-Setup.exe` as administrator, then press Ctrl+F5 in the browser.
