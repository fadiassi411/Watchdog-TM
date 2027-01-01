# Watchdog TM V5.0.0

New interface. Monitoring, alarms, email, phone notifications, PLC communication and the database are the same as V4.9.0.

- The dashboard opens with one sentence that says whether every temperature is in range.
- High and low alarms, and sensors with no valid reading, are listed at the top with the Acknowledge button.
- Each block shows the last 24 hours against the allowed range.
- The dashboard says when a sensor has no alarm limits.
- When the browser loses the server, a message appears and the last readings are dimmed.
- The menu is at the left on a computer and behind a Menu button on a phone. Day and night colors can be chosen for each browser.
- The page waits for all its files before it starts, so a slow file no longer causes an error.

The Help guide is updated for the new screens.

To return to V4.9.0, run `Watchdog-TM-Server-4.9.0-Setup.exe`. The database, license, users and history are kept.

## Upgrade

1. Download a database backup from **Backup and restore**.
2. Run `Watchdog-TM-Server-5.0.0-Setup.exe` as administrator, then press Ctrl+F5 in the browser.
