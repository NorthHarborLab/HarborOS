# __APP_ID__

This Linux x64 service uses the exported .NET 11 SDK in server/vendor.
Run `dotnet restore server -r linux-x64` once and retain the lockfile.
Run `./build-mbpkg.sh` without signing keys to prepare stage/.
Review the candidate before signing it in a separate trusted environment.

```sh
mistyberry-packager pack stage __APP_ID__.mbpkg "$PRIVATE_KEY" "$PUBLIC_KEY"
mistyberry-packager verify __APP_ID__.mbpkg "$PUBLIC_KEY"
```

It has no web entry. Use `--daemon` when generating a service that must stay active.
