# The old arm

What posed Slappy's arms before APE's arm became the only one. Kept to read, or to bring something back from: nothing here
is built, and no code uses it. The last commit where it ran is tagged `old-arm-last`.

- `Pr96/`: the arm from pull request 96, with its own points path, that the "New arm movement" switch chose when off.
- `ArmReach.cs`, `ElbowSwing.cs`, `NaturalArm.cs`: the scored arm in between - the elbow's way kept or swung by a cost, the
  reach judged, the arm of a grip. `Hands.OldArm.cs`: its part of `Hands.cs`.
- `SkinTrack.Torso.cs`, `BodyCapsules.cs`, `SkinSurfaceGame.Capsules.cs`: the torso's points and the capsules it kept out of.
- `SkinSurfaceGame.Reach.cs`, `SkinSurface.NearestReached.cs`: a landing too near the shoulder moved to where it reached.
- `ArmJitter.cs`, `ArmRecord.cs`: its dev readouts.
- `tests/`: the offline checks of all that.

The files named after a source file (`Hands.OldArm.cs` and so on) are pieces cut out of it, each with the lines it was at.
