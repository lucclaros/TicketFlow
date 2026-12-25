# Passwords, lockouts and repeated sign-in prompts

> Synthetic demo document, written for TicketFlow's demo data. Its policies, names and numbers are fictitious.

## Reset a forgotten password

Open the self-service portal and choose **Forgot password**. The reset link goes to your recovery email
address and expires after one hour.

## A locked account

An account locks after five failed sign-ins in a row, and unlocks by itself after 15 minutes: waiting is
faster than a ticket. If it locks again at once, a device still uses an old password. Check your phone's
mail app first.

## The mail app keeps asking for the password

After a password change, the desktop mail app may keep the old one.

1. Close the mail app.
2. Open the system's credential manager and remove the entries of the mail service.
3. Open the mail app again, and sign in once with the new password.

## Password rules

A password has at least 14 characters. Four unrelated words are easier to remember than a short, complex
password. Passwords never expire, but change yours at once if you think someone else knows it, and tell
support.
