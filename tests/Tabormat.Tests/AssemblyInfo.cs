// Fixtures (classes) run in parallel, the tests inside one fixture stay sequential. The number of workers comes from the runner:
// `dotnet test -- NUnit.NumberOfTestWorkers=N` (the gate passes NUNIT_WORKERS); without it NUnit uses the processor count.
// A fixture that touches process-wide state or measures wall-clock time is marked [NonParallelizable] (runs alone) with the reason.
[assembly: Parallelizable(ParallelScope.Fixtures)]
