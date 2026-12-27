# __APP_ID__

This Linux x64 service uses the exported .NET 11 SDK in server/vendor.
Run `dotnet restore server -r linux-x64` once and retain the lockfile.
Run `./build-hpkg.sh` without signing keys to prepare stage/.
Review the candidate before signing it in a separate trusted environment.

```sh
harbor-packager pack stage __APP_ID__.hpkg "$PRIVATE_KEY" "$PUBLIC_KEY"
harbor-packager verify __APP_ID__.hpkg "$PUBLIC_KEY"
```

It has no web entry. Use `--daemon` when generating a service that must stay active.
