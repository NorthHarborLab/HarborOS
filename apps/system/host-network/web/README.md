# MistyBerry NIC (`@mistyberry/host-network`)

Vue 3 + TypeScript Windows 11 Fluent Design frontend for the protected `host-network` system `.mbpkg` package:

- **Physical & System Network Interfaces**: Inspect real-time link speed, carrier, MTU, MAC, IPv4/IPv6 CIDRs, RX/TX packet counters, and configure host network persistence (`NetworkManager` / `systemd-networkd` / `netplan` / `ifupdown`) with 30-second anti-lockout auto-rollback confirmation.
- **WireGuard Virtual Networking**: Manage Hub Gateway, Site-to-Site, and Client tunnels (`wg*`) with reboot-persistent toggle switches, `.conf` import (`PreUp`/`PostUp` stripping warnings), IPAM peer provisioning, and 100% local pure-TypeScript `<svg>` QR code client export (compatible with offline intranets & non-HTTPS contexts).
- **Routing & Connectivity Diagnostics**: Filter host IPv4/IPv6 kernel routing tables, inspect effective global DNS servers, and run controlled `Ping (ICMP)` or `TCP` port probes bound to any source interface (such as `wg0`).
