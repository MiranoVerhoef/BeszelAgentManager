# Proxmox setup (4.22.0 beta)

Open **Features → Proxmox monitoring → Configure**. URL and masked token are
shown first; node/TLS controls are under collapsed **Advanced**. **Tutorial** opens
the upstream setup guide. Certificate-check status and any required TLS-risk consent
remain visible outside Advanced. The guide edits the same
four environment variables available in Environment Tables; it has no second
configuration store. It does not install an agent on Proxmox or create Hub hosts.
Guests are shown under this existing agent's system and in the Proxmox Guests
overview. For node metrics and guests grouped together, run an agent on the node.
See the [upstream guide](https://beszel.dev/guide/proxmox).

Use a read-only `PVEAuditor` token in `USER@REALM!TOKENID=SECRET` format. On Windows,
point the API URL at the remote node. The token is masked and excluded from change
logs and diagnostics. Review diagnostic ZIPs before sharing them regardless.

| Variable | Agent default | Purpose |
| --- | --- | --- |
| `DOCKER_STOPPED_CONTAINERS` | `false` | Report stopped, exited and paused Docker containers. |
| `PROXMOX_TOKEN` | Unset | Enable Proxmox guest collection with an API token. |
| `PROXMOX_URL` | `https://localhost:8006` | API base address; a bare host:port uses HTTPS. |
| `PROXMOX_NODE` | Auto-detected | Select one node. |
| `PROXMOX_INSECURE_TLS` | `true` | Skip certificate verification when true. |

These are [upstream defaults](https://beszel.dev/guide/environment-variables), not
values automatically injected by the manager. The guide recommends explicit
`PROXMOX_INSECURE_TLS=false` for new setups. Existing unset/true settings remain
visible as such. Skipping verification or using HTTP requires explicit risk
consent. Verified HTTPS needs a certificate trusted by Windows; `CA_CERT_FILE`
affects the Hub connection only. No certificates are automatically trusted.

**Save** does not apply or restart anything. **Save and apply** is offered
only for an installed agent 0.22+; it restarts the agent and applies all saved
pending settings (with a short confirmation when other changes are already pending).
The Hub must also be 0.22+. No API connectivity or successful
guest collection is claimed by saving/applying. Clearing the token removes only
the four Proxmox settings; apply afterward to stop their use by a running agent.
These credential/endpoint settings are not eligible for power-profile overrides.

## Installer test steps

1. Install either 4.22.0-rc1 edition; confirm the GUI tag and existing beta features.
2. Search Environment Tables by the five names/descriptions; check defaults and
   verify false is kept as an explicit override. API tokens must remain masked.
3. Open Proxmox setup and cancel; confirm no settings changed. Test an invalid
   token, non-HTTP API URL and invalid node name: saving must refuse without partial
   replacement, and logs must not contain the attempted token.
4. Configure a test node using read-only credentials. Check that selecting skipped
   verification/HTTP requires consent. Save only, then reopen: raw values and other
   pending settings must be preserved. Inherit/default must not silently become
   an explicit insecure flag.
5. On agent/Hub 0.22+, explicitly apply; verify guests under the existing system
   rather than new hosts. Test node selection and certificate verification with a
   trusted certificate. Older/missing agents must offer save-only guidance.
6. Clear the token and apply; confirm only Proxmox settings are removed and other
   monitoring/settings remain. Inspect a diagnostics ZIP for token redaction.
7. Force an Apply failure on a disposable VM and verify the guide reports saved,
   not applied. An old matching fingerprint must not turn a failed operation into
   success. Invalid-input messages must be visible without searching below the form.

Unit tests cover validation, mapping, precedence, preservation and redaction, not
live Proxmox access, certificates, guest data, Windows installer UI or hardware.
