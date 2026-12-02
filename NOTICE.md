# Notices

## Third-party software

| Component | License | Use |
|---|---|---|
| [TruckLib.HashFs](https://github.com/sk-zk/TruckLib.HashFs) (sk-zk) | GPL-2.0 | reading the game's `.scs` archives (cargo, skills, economy, locale, driver portraits) |
| [TruckLib](https://github.com/sk-zk/TruckLib) with TruckLib.Core, TruckLib.Sii, TruckLib.Models (sk-zk) | GPL-2.0 | reading the game's map sectors for the map tab |
| [RBush](https://www.nuget.org/packages/RBush) | MIT | dependency of TruckLib |
| [GisDeflate](https://www.nuget.org/packages/GisDeflate) (sk-zk) | MIT | dependency of TruckLib.HashFs |
| [Microsoft.Data.Sqlite](https://www.nuget.org/packages/Microsoft.Data.Sqlite) | MIT | local state |
| [System.IO.Hashing](https://www.nuget.org/packages/System.IO.Hashing) | MIT | dependency of TruckLib.HashFs |

The ScsC/BSII save format handling was written from scratch, following the format as documented by
[decrypt_truck](https://lib.rs/crates/decrypt_truck) (MIT) and SII_Decrypt.

## Trademarks

Euro Truck Simulator 2, American Truck Simulator and SCS Software are trademarks of SCS Software s.r.o.
This project is not affiliated with, endorsed by or supported by SCS Software.

## Game content

The repository and the release contain no files from the game. City and cargo names, economy values, driver
portraits, the road map and the map picture are read at runtime from the user's own installation and cached locally
on that machine.
