# Pinned browser assets

These prebuilt files are checked in so `dotnet build`, `dotnet pack` and package consumers do not require Node.js, npm or Python. No CDN is used.

Sources: @formio/js 5.7.0, bootstrap 5.3.8, bootstrap-icons 1.11.3 (see survey-extensions/package-lock.json). MIT notices are in licenses/ and included in UI packages.

When upgrading, replace the matching distribution files and licenses from the locked packages, refresh SHA256SUMS, and run the JS and browser regression suites. npm is only needed for that upstream refresh and optional frontend development/testing.
