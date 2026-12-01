# Security Policy

## Reporting a vulnerability
Please **do not** open a public issue for security problems.
Use GitHub's private vulnerability reporting instead: **Security → Report a vulnerability** on
https://github.com/exentis-tech/AnydeskPassTyper.

## Design summary
- Credentials are encrypted with Windows DPAPI (CurrentUser scope) and decrypted only at typing time.
- Decrypted characters are held in a `char[]` that is wiped straight after use.
- Input is sent only to windows of allowed processes (default: `anydesk`).
- The clipboard is never used.
- The audit log never contains passwords.

## Recommendations for organisations
- Sign the exe and MSI with your code-signing certificate (`SIGN_THUMBPRINT` in `build.cmd`).
- Use Windows LAPS for local admin accounts, so each device has a unique, rotating password.
- Deploy the HKLM policy to lock `AllowedProcesses` to your AnyDesk client.
