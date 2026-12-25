# Watchdog TM V4.7.0

V4.7.0 sends temperature alarms to phones as push notifications. Database, configuration, users, levels, passwords, license and history are kept. No values are written to the PLC.

Earlier releases remain available unchanged on GitHub (V4.6.0, V4.5.1, V4.5.0 and older). See [Rollback](Rollback.md).

## Set up phone notifications

1. Install the free **ntfy** app from Google Play or the App Store on each phone.
2. In Watchdog TM, open **Settings → Phone notifications**, tick **Send alarms to phones** and select **Save and send test**.
3. In the app, select **+** and enter the channel name exactly as shown. Allow notifications when the phone asks.
4. Select **Save and send test** again. The phone should ring.

## What is sent

- **High alarm** and **low alarm**: urgent notification with the sensor, temperature, limit, location, site and time.
- **Return to normal**: a quieter notification.
- Every sensor with an alarm limit is included. Any sensor can be switched off on the same page.
- Alarm limits, delay and hysteresis are the ones already set on the dashboard. Email is separate: use either one or both.

## Good to know

- **Internet:** the server needs an internet connection to reach phones. If it is down, Watchdog keeps trying for 24 hours and shows the problem in the status bar. Keep email or an on-site alarm as a second warning.
- **Privacy:** on the public ntfy server, anyone who knows the channel name can read the notifications. Watchdog creates a long random name; keep it private, and generate a new one if it leaks or a staff member leaves. You can also use your own ntfy server with an access token, which is stored encrypted.
- **Sent** in the history means the notification server accepted the message. It does not confirm that a phone received it.
- **Phone settings:** silent mode, Do Not Disturb and battery saving can mute notifications. Test each phone as it is normally used at night.
- Notifications are off until you switch them on, and are never sent in demonstration mode.

## Also in this version

- The test email buttons can no longer send twice on a double click.
- An encryption component used by the email library was updated to fix published security advisories.

## Who can change it

The Administrator, and user levels with **Email and phone notification settings** ticked. Existing levels that could change email settings can also change phone notifications.

## Upgrade

1. Download a database backup from **Backup and restore**.
2. Run `Watchdog-TM-Server-4.7.0-Setup.exe` as administrator, then press Ctrl+F5 in the browser.
