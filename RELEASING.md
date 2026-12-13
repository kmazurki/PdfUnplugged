# Releasing

The version lives in one place, `<Version>` in `src/PdfUnplugged/PdfUnplugged.csproj`, and follows
[semantic versioning](https://semver.org):

- **patch** (1.1.0 → 1.1.1): bug fixes only
- **minor** (1.1.0 → 1.2.0): new features; everything that worked still works
- **major** (1.1.0 → 2.0.0): something users rely on changes or goes away

To release, from a clean `main`:

```
python build/bump.py minor           # or patch / major / x.y.z: sets the version, commits, tags with your notes
git push origin main v1.2.0          # GitHub Actions builds, tests and publishes the release
```

`bump.py` opens your editor for the release notes (or takes `--notes` / `--notes-file`) and never pushes.
The [Release workflow](.github/workflows/release.yml) refuses to publish if the tag and the csproj version differ.
