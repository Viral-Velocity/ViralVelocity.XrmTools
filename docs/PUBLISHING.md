# Publishing to the XrmToolBox Tool Library

The Tool Library lists packages from nuget.org that are registered on the XrmToolBox portal.

## How publishing works

- `.github/workflows/build.yml` builds the four tools on a Windows runner for every push, and uploads the packages as a build artifact.
- When a GitHub **release** is published, the same workflow signs in to nuget.org with **Trusted Publishing** (GitHub's OIDC token is exchanged for a short-lived key) and pushes the four packages. No API key is stored in the repository.
- One-off setup on nuget.org: a Trusted Publishing policy for owner `Viral-Velocity`, repository `ViralVelocity.XrmTools`, workflow file `build.yml`; and a repository variable `NUGET_USER` holding the nuget.org profile name.

## Each release

1. Bump `<Version>` in `build/Common.props` (format `1.YYYY.M.build`, for example `1.2026.12.2`). The assembly and package versions must match, or the Tool Library always shows an update as available.
2. Update `<releaseNotes>` in the four `.nuspec` files.
3. Publish a GitHub release tagged `v` + the version. Watch the **build** workflow; nuget.org then validates and indexes the packages (usually within an hour).
4. First release only: register each package id on the XrmToolBox portal (`ViralVelocity.MorningCheck`, `ViralVelocity.RecordXray`, `ViralVelocity.CopilotReady`, `ViralVelocity.LicenceOptimiser`). They appear in the Tool Library after validation.

## Launch checklist (for the name)

- [ ] A Velocity Hub post per tool on viralvelocity.co.uk with a short video or GIF, linking to the GitHub repo.
- [ ] A "Viral Velocity XrmTools" page on the website listing all four tools (the tools' About boxes already link to the site).
- [ ] LinkedIn post per tool from the company page and your profile.
- [ ] Share in the XrmToolBox and Power Platform community channels.
- [ ] Add the GitHub repo and Tool Library listings to the website's inbound-links list.
