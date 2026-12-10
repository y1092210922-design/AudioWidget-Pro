# Third-Party Notices & Attributions

AudioWidget Pro builds upon and acknowledges the following open-source work:

## FxSound (`fxsound2/fxsound-app`)
- **Repository**: https://github.com/fxsound2/fxsound-app
- **License**: GNU Affero General Public License v3.0 (AGPL-3.0)
- **Usage**:
  - `native/FxEngine.cpp` links against the official open-source `dsp` (`DfxDsp`) and `audiopassthru` (`AudioPassthru`) C++ modules from `fxsound2/fxsound-app` to build `FxEngine.dll`.
  - The 13 standard `.fac` presets inside `presets/BuiltIn/` (`1.fac`–`12.fac`, `Default.fac`) originate from `fxsound2/fxsound-app`.
  - The optional WHQL-signed virtual audio driver (`fxvad.sys` / `fxvad.inf` / `fxvadntamd64.cat` / `fxdevcon64.exe`) included in binary portable releases originates from the official FxSound distribution.

In accordance with GNU AGPL-3.0, this project is licensed under the GNU AGPL-3.0 (see [LICENSE](./LICENSE)).
