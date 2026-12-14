// Fixtures (classes) run in parallel, the tests inside one fixture stay sequential. The number of workers comes from the runner:
// `dotnet test -- NUnit.NumberOfTestWorkers=N` (the gate passes NUNIT_WORKERS); without it NUnit uses the processor count.
// bUnit contexts are created per test, so fixtures share no rendering state; a fixture that touches process-wide state is
// marked [NonParallelizable] (runs alone) with the reason.
[assembly: Parallelizable(ParallelScope.Fixtures)]
