using Xunit;
using Xunit.Sdk;
using Xunit.v3;

// WPF pack URIs cache resource assembly identities per process, so plugin-host tests
// must not activate the same package name into two collectible contexts concurrently.
[assembly: Parallelization(Mode = ParallelMode.None)]
