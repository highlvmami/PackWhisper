# Security policy

The Turkish version of this page is [SECURITY.md](SECURITY.md); both say the same thing.

## Supported versions

Only the latest published release receives security fixes.

## Reporting a vulnerability

If you find a security problem, please do not open a public issue. Instead, use "Report a vulnerability" in the **Security** tab of this repository to send a private report. Please include which version is affected, how to reproduce the problem and what its impact is.

What to expect: we will say within a few days that we have seen your report, and when a fix is ready we will announce the release and thank you. This is a personal project, so we cannot promise a fixed response time.

## Scope

The following are of particular interest:

- The local server becoming reachable outside `127.0.0.1`, a bypass of the access token, or a bypass of the Host and Origin checks.
- Packet contents being written to disk, to the database or to a log.
- A crash, memory exhaustion or code execution caused by a malformed pcap or pcapng file.
- An update package being applied without verification.
- Unexpected code execution when loading a plugin. Plugins are DLLs that the user places themselves and they run with full trust; only use plugins you trust.

Out of scope: vulnerabilities in Npcap itself (report those to the Npcap project) and anything that can be done with privileges the user already has on their own computer.
