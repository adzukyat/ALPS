using System.Runtime.CompilerServices;

// The tests drive the ALPS Timeline window the way a user does, and some of that (keeping the
// Timeline window shut, the window's own drags) is not part of the public surface.
[assembly: InternalsVisibleTo("AdzukiSoft.ALPS.EditorUiTests")]
[assembly: InternalsVisibleTo("AdzukiSoft.ALPS.EditorTests")]
