using BlazorFlow.Core.Graph;
using BlazorFlow.Core.Models;
using BlazorFlow.Core.Serialization;
using BlazorFlow.Execution;

namespace BlazorFlow.Tests;

public class FlowExecutionEngineTests
{
    private sealed class ConstData(double value)
    {
        public double Value { get; set; } = value;
    }

    private sealed class TrackedHandle : IDisposable
    {
        public bool IsDisposed { get; private set; }
        public void Dispose() => IsDisposed = true;
    }

    private sealed class DoubleConstExecutor : INodeExecutor<ConstData>
    {
        public int ExecutionCount { get; private set; }

        public ValueTask<NodeExecutionResult> ExecuteAsync(
            NodeModel<ConstData> node,
            NodeExecutionContext context,
            CancellationToken cancellationToken)
        {
            ExecutionCount++;
            return ValueTask.FromResult(context.FirstOutput(node.Data.Value));
        }
    }

    private static (
        FlowController Controller,
        NodeModel<ConstData> A,
        NodeModel<ConstData> B,
        NodeModel C,
        NodeModel D,
        NodeModel<ConstData> X,
        NodeModel Y,
        Dictionary<string, int> Counts)
        BuildBranchingGraph()
    {
        var controller = new FlowController();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);

        var a = new NodeModel<ConstData> { Id = "A", Type = "const", Data = new ConstData(10) };
        var aOut = a.AddPort(PortType.Output, PortAlignment.Right, "number", label: "Out");

        var b = new NodeModel<ConstData> { Id = "B", Type = "const", Data = new ConstData(5) };
        var bOut = b.AddPort(PortType.Output, PortAlignment.Right, "number", label: "Out");

        var c = new NodeModel { Id = "C", Type = "add" };
        var cIn1 = c.AddPort(PortType.Input, PortAlignment.Left, "number", label: "Left");
        var cIn2 = c.AddPort(PortType.Input, PortAlignment.Left, "number", label: "Right");
        var cOut = c.AddPort(PortType.Output, PortAlignment.Right, "number", label: "Sum");

        var d = new NodeModel { Id = "D", Type = "double" };
        var dIn = d.AddPort(PortType.Input, PortAlignment.Left, "number", label: "In");
        d.AddPort(PortType.Output, PortAlignment.Right, "number", label: "Out");

        // Independent branch X -> Y
        var x = new NodeModel<ConstData> { Id = "X", Type = "const", Data = new ConstData(3) };
        var xOut = x.AddPort(PortType.Output, PortAlignment.Right, "number", label: "Out");

        var y = new NodeModel { Id = "Y", Type = "double" };
        var yIn = y.AddPort(PortType.Input, PortAlignment.Left, "number", label: "In");
        y.AddPort(PortType.Output, PortAlignment.Right, "number", label: "Out");

        controller.AddNode(a, recordHistory: false);
        controller.AddNode(b, recordHistory: false);
        controller.AddNode(c, recordHistory: false);
        controller.AddNode(d, recordHistory: false);
        controller.AddNode(x, recordHistory: false);
        controller.AddNode(y, recordHistory: false);

        controller.AddEdge(new EdgeModel { Id = "e-ac", SourceNodeId = "A", SourcePortId = aOut.Id, TargetNodeId = "C", TargetPortId = cIn1.Id }, recordHistory: false);
        controller.AddEdge(new EdgeModel { Id = "e-bc", SourceNodeId = "B", SourcePortId = bOut.Id, TargetNodeId = "C", TargetPortId = cIn2.Id }, recordHistory: false);
        controller.AddEdge(new EdgeModel { Id = "e-cd", SourceNodeId = "C", SourcePortId = cOut.Id, TargetNodeId = "D", TargetPortId = dIn.Id }, recordHistory: false);
        controller.AddEdge(new EdgeModel { Id = "e-xy", SourceNodeId = "X", SourcePortId = xOut.Id, TargetNodeId = "Y", TargetPortId = yIn.Id }, recordHistory: false);

        return (controller, a, b, c, d, x, y, counts);
    }

    private static NodeExecutorRegistry BuildMathRegistry(Dictionary<string, int> counts)
    {
        void Bump(string id) => counts[id] = counts.TryGetValue(id, out var n) ? n + 1 : 1;

        var registry = new NodeExecutorRegistry();
        registry.Register<ConstData>("const", (node, ctx, _) =>
        {
            Bump(node.Id);
            return ValueTask.FromResult(ctx.FirstOutput(node.Data.Value));
        });
        registry.Register("add", (ctx, _) =>
        {
            Bump(ctx.Node.Id);
            var left = ctx.GetInputByLabel<double>("Left");
            var right = ctx.GetInputByLabel<double>("Right");
            return ValueTask.FromResult(ctx.FirstOutput(left + right));
        });
        registry.Register("double", (ctx, _) =>
        {
            Bump(ctx.Node.Id);
            var input = ctx.GetInputByLabel<double>("In");
            return ValueTask.FromResult(ctx.FirstOutput(input * 2.0));
        });
        return registry;
    }

    [Fact]
    public async Task ManualMode_ExecutesTopologicallyCachesIntactBranchesAndPropagatesDirtyOnlyDownstream()
    {
        var (controller, a, b, c, d, x, y, counts) = BuildBranchingGraph();
        var registry = BuildMathRegistry(counts);

        await using var engine = new FlowExecutionEngine(controller, registry);

        // 1. Initial RunAll executes all 6 nodes
        var run1 = await engine.RunAllAsync();
        Assert.Equal(ExecutionRunStatus.Completed, run1.Status);
        Assert.Equal(6, run1.ExecutedNodeIds.Count);
        Assert.Empty(run1.CachedNodeIds);

        // Verify computed outputs: D = (10 + 5) * 2 = 30, Y = 3 * 2 = 6
        Assert.True(engine.Cache.TryGetOutput<double>("D", d.Ports.First(p => p.Type == PortType.Output).Id, out var dVal));
        Assert.Equal(30.0, dVal);
        Assert.True(engine.Cache.TryGetOutput<double>("Y", y.Ports.First(p => p.Type == PortType.Output).Id, out var yVal));
        Assert.Equal(6.0, yVal);
        Assert.All(controller.Graph.Nodes, n => Assert.Equal(NodeExecutionState.Completed, n.ExecutionState));

        // 2. Second RunAll reuses entire cache (0 executed)
        var run2 = await engine.RunAllAsync();
        Assert.Empty(run2.ExecutedNodeIds);
        Assert.Equal(6, run2.CachedNodeIds.Count);

        // 3. Pure visual move/selection MUST NOT dirty any node
        controller.ApplyClientNodesMoved([new NodeMovedArgs("A", 100, 200)]);
        controller.SelectNodes(["A"]);
        Assert.Empty(engine.DirtyNodeIds);

        // 4. Editing A marks ONLY A, C, D as Stale (B, X, Y stay Completed)
        a.Data.Value = 20;
        controller.NotifyNodeDataChanged("A", nameof(ConstData.Value));

        Assert.Equal(NodeExecutionState.Stale, a.ExecutionState);
        Assert.Equal(NodeExecutionState.Stale, c.ExecutionState);
        Assert.Equal(NodeExecutionState.Stale, d.ExecutionState);
        Assert.Equal(NodeExecutionState.Completed, b.ExecutionState);
        Assert.Equal(NodeExecutionState.Completed, x.ExecutionState);
        Assert.Equal(NodeExecutionState.Completed, y.ExecutionState);

        // 5. Re-run executes ONLY A, C, D while reusing cached B, X, Y
        var run3 = await engine.RunDirtyAsync();
        Assert.Equal(ExecutionRunStatus.Completed, run3.Status);
        Assert.Equal(["A", "C", "D"], run3.ExecutedNodeIds);
        Assert.Equal(3, run3.CachedNodeIds.Count);
        Assert.Equal(1, counts["B"]);
        Assert.Equal(1, counts["X"]);
        Assert.Equal(1, counts["Y"]);
        Assert.Equal(2, counts["A"]);
        Assert.Equal(2, counts["C"]);
        Assert.Equal(2, counts["D"]);

        Assert.True(engine.Cache.TryGetOutput<double>("D", d.Ports.First(p => p.Type == PortType.Output).Id, out var dVal2));
        Assert.Equal(50.0, dVal2); // (20 + 5) * 2

        // 6. Force recompute re-executes all 6 nodes
        var run4 = await engine.RunAllAsync(forceRecompute: true);
        Assert.Equal(6, run4.ExecutedNodeIds.Count);
        Assert.Equal(2, counts["X"]);
    }

    [Fact]
    public async Task RunToNodeAndStepNext_ExecuteMinimalUpstreamConeAndSingleSteps()
    {
        var (controller, _, _, c, d, x, y, counts) = BuildBranchingGraph();
        var registry = BuildMathRegistry(counts);
        await using var engine = new FlowExecutionEngine(controller, registry, new FlowExecutionOptions
        {
            Mode = ExecutionMode.StepByStep
        });

        // RunToNode("C") executes ONLY A, B, C — D, X, Y stay untouched
        var toC = await engine.RunToNodeAsync("C");
        Assert.Equal(ExecutionRunStatus.Completed, toC.Status);
        Assert.Equal(3, toC.ExecutedNodeIds.Count);
        Assert.Contains("A", toC.ExecutedNodeIds);
        Assert.Contains("B", toC.ExecutedNodeIds);
        Assert.Contains("C", toC.ExecutedNodeIds);
        Assert.Equal(NodeExecutionState.Idle, d.ExecutionState);
        Assert.Equal(NodeExecutionState.Idle, x.ExecutionState);
        Assert.Equal(NodeExecutionState.Idle, y.ExecutionState);

        // RunToNode("D") reuses cached A, B, C and executes ONLY D
        var toD = await engine.RunToNodeAsync("D");
        Assert.Equal(["D"], toD.ExecutedNodeIds);
        Assert.Equal(3, toD.CachedNodeIds.Count);

        // StepNextAsync finishes remaining independent branch X -> Y one node at a time
        var step1 = await engine.StepNextAsync();
        Assert.True(step1.Executed);
        Assert.Equal("X", step1.NodeId);
        Assert.Equal(NodeExecutionState.Completed, step1.State);
        Assert.True(step1.HasMoreSteps);
        Assert.Equal(1, step1.RemainingCount);

        var step2 = await engine.StepNextAsync();
        Assert.True(step2.Executed);
        Assert.Equal("Y", step2.NodeId);
        Assert.False(step2.HasMoreSteps);
        Assert.Equal(0, step2.RemainingCount);

        var step3 = await engine.StepNextAsync();
        Assert.False(step3.Executed);
        Assert.Null(step3.NodeId);
    }

    [Fact]
    public async Task AutoMode_DebouncesRapidEditsAndCooperativelyCancelsInFlightRuns()
    {
        var controller = new FlowController();
        var src = new NodeModel<ConstData> { Id = "src", Type = "const", Data = new ConstData(1) };
        var srcOut = src.AddPort(PortType.Output, PortAlignment.Right, "number", label: "Out");

        var slow = new NodeModel { Id = "slow", Type = "slow" };
        var slowIn = slow.AddPort(PortType.Input, PortAlignment.Left, "number", label: "In");
        var slowOut = slow.AddPort(PortType.Output, PortAlignment.Right, "number", label: "Out");

        controller.AddNode(src, recordHistory: false);
        controller.AddNode(slow, recordHistory: false);
        controller.AddEdge(new EdgeModel
        {
            Id = "e1",
            SourceNodeId = "src",
            SourcePortId = srcOut.Id,
            TargetNodeId = "slow",
            TargetPortId = slowIn.Id
        }, recordHistory: false);

        var slowStartedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationsObserved = 0;
        var completedValues = new List<double>();

        var registry = new NodeExecutorRegistry();
        registry.Register<ConstData>("const", (node, ctx, _) => ValueTask.FromResult(ctx.FirstOutput(node.Data.Value)));
        registry.Register("slow", async (ctx, ct) =>
        {
            var v = ctx.GetInputByLabel<double>("In");
            if (v == 10)
            {
                slowStartedTcs.TrySetResult();
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), ct);
                }
                catch (OperationCanceledException)
                {
                    Interlocked.Increment(ref cancellationsObserved);
                    throw;
                }
            }

            completedValues.Add(v * 10);
            return ctx.FirstOutput(v * 10);
        });

        await using var engine = new FlowExecutionEngine(controller, registry, new FlowExecutionOptions
        {
            Mode = ExecutionMode.Auto,
            AutoRunDebounce = TimeSpan.FromMilliseconds(35)
        });

        // 1. Trigger a slow run with value 10
        src.Data.Value = 10;
        controller.NotifyNodeDataChanged("src");
        await slowStartedTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));

        // 2. While slow(10) is running, burst rapid slider edits (20 -> 30 -> 40)
        src.Data.Value = 20;
        controller.NotifyNodeDataChanged("src");
        src.Data.Value = 30;
        controller.NotifyNodeDataChanged("src");
        src.Data.Value = 40;
        controller.NotifyNodeDataChanged("src");

        await engine.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(cancellationsObserved >= 1);
        Assert.Equal(NodeExecutionState.Completed, slow.ExecutionState);
        Assert.True(engine.Cache.TryGetOutput<double>("slow", slowOut.Id, out var finalVal));
        Assert.Equal(400.0, finalVal);
        Assert.Single(completedValues); // Debounced burst executed once with final value 40!
    }

    [Fact]
    public async Task TopologyRemoval_DisposesCachedHandlesAndDirtiesDownstreamTarget()
    {
        var controller = new FlowController();
        var producer = new NodeModel { Id = "prod", Type = "producer" };
        var pOut = producer.AddPort(PortType.Output, PortAlignment.Right, "handle", label: "Out");

        var consumer = new NodeModel { Id = "cons", Type = "consumer" };
        var cIn = consumer.AddPort(PortType.Input, PortAlignment.Left, "handle", label: "In");
        consumer.AddPort(PortType.Output, PortAlignment.Right, "text", label: "Out");

        controller.AddNode(producer, recordHistory: false);
        controller.AddNode(consumer, recordHistory: false);
        controller.AddEdge(new EdgeModel
        {
            Id = "e1",
            SourceNodeId = "prod",
            SourcePortId = pOut.Id,
            TargetNodeId = "cons",
            TargetPortId = cIn.Id
        }, recordHistory: false);

        var handle = new TrackedHandle();
        var registry = new NodeExecutorRegistry();
        registry.Register("producer", (ctx, _) => ValueTask.FromResult(ctx.FirstOutput(handle)));
        registry.Register("consumer", (ctx, _) => ValueTask.FromResult(ctx.FirstOutput(ctx.Inputs.HasValue(cIn.Id))));

        await using var engine = new FlowExecutionEngine(controller, registry);
        await engine.RunAllAsync();

        Assert.False(handle.IsDisposed);
        Assert.Equal(NodeExecutionState.Completed, consumer.ExecutionState);

        // Removing producer disposes its handle AND marks consumer Stale because its incoming edge vanished
        controller.RemoveNode("prod");
        await engine.WaitForIdleAsync();

        Assert.True(handle.IsDisposed);
        Assert.False(engine.Cache.HasNodeResult("prod"));
        Assert.Equal(NodeExecutionState.Stale, consumer.ExecutionState);
    }

    [Fact]
    public async Task FanInMultiConnections_ProgressEvents_AndErrorHandlingWorkCorrectly()
    {
        var controller = new FlowController();
        var n1 = new NodeModel<ConstData> { Id = "n1", Type = "const", Data = new ConstData(4) };
        var n1Out = n1.AddPort(PortType.Output, PortAlignment.Right, "number");
        var n2 = new NodeModel<ConstData> { Id = "n2", Type = "const", Data = new ConstData(6) };
        var n2Out = n2.AddPort(PortType.Output, PortAlignment.Right, "number");

        var sum = new NodeModel { Id = "sum", Type = "sum" };
        var sumIn = sum.AddPort(PortType.Input, PortAlignment.Left, "number", maxConnections: 10, label: "Values");
        var sumOut = sum.AddPort(PortType.Output, PortAlignment.Right, "number", label: "Total");

        var boom = new NodeModel { Id = "boom", Type = "fail" };
        var boomIn = boom.AddPort(PortType.Input, PortAlignment.Left, "number");
        var boomOut = boom.AddPort(PortType.Output, PortAlignment.Right, "number");

        var afterBoom = new NodeModel { Id = "after", Type = "const" };
        var afterIn = afterBoom.AddPort(PortType.Input, PortAlignment.Left, "number");

        controller.AddNode(n1, recordHistory: false);
        controller.AddNode(n2, recordHistory: false);
        controller.AddNode(sum, recordHistory: false);
        controller.AddNode(boom, recordHistory: false);
        controller.AddNode(afterBoom, recordHistory: false);

        controller.AddEdge(new EdgeModel { Id = "e1", SourceNodeId = "n1", SourcePortId = n1Out.Id, TargetNodeId = "sum", TargetPortId = sumIn.Id }, recordHistory: false);
        controller.AddEdge(new EdgeModel { Id = "e2", SourceNodeId = "n2", SourcePortId = n2Out.Id, TargetNodeId = "sum", TargetPortId = sumIn.Id }, recordHistory: false);
        controller.AddEdge(new EdgeModel { Id = "e3", SourceNodeId = "sum", SourcePortId = sumOut.Id, TargetNodeId = "boom", TargetPortId = boomIn.Id }, recordHistory: false);
        controller.AddEdge(new EdgeModel { Id = "e4", SourceNodeId = "boom", SourcePortId = boomOut.Id, TargetNodeId = "after", TargetPortId = afterIn.Id }, recordHistory: false);

        var progressReports = new List<double>();
        var started = new List<string>();
        var completed = new List<string>();
        var failed = new List<string>();

        var constExec = new DoubleConstExecutor();
        var registry = new NodeExecutorRegistry();
        registry.Register("const", constExec);
        registry.Register("sum", (ctx, _) =>
        {
            ctx.ReportProgress(0.5, "Summing");
            var values = ctx.GetInputsByLabel<double>("Values");
            ctx.ReportProgress(1.0, "Done");
            return ValueTask.FromResult(ctx.OutputByLabel("Total", values.Sum()));
        });
        registry.Register("fail", (_, _) => throw new InvalidOperationException("Simulated node error"));

        await using var engine = new FlowExecutionEngine(controller, registry);
        engine.NodeStarted += e => started.Add(e.NodeId);
        engine.NodeProgress += e => progressReports.Add(e.Progress);
        engine.NodeCompleted += e => completed.Add(e.NodeId);
        engine.NodeFailed += e => failed.Add(e.NodeId);

        var summary = await engine.RunAllAsync();

        Assert.Equal(ExecutionRunStatus.Failed, summary.Status);
        Assert.Equal([0.5, 1.0], progressReports);
        Assert.True(engine.Cache.TryGetOutput<double>("sum", sumOut.Id, out var total));
        Assert.Equal(10.0, total);
        Assert.Equal(["boom"], failed);
        Assert.Contains("after", summary.SkippedNodeIds);
        Assert.DoesNotContain("after", started);
        Assert.Equal(NodeExecutionState.Error, boom.ExecutionState);
        Assert.Equal("Simulated node error", boom.ExecutionMessage);
        Assert.Equal(NodeExecutionState.Stale, afterBoom.ExecutionState);
        Assert.Equal(2, constExec.ExecutionCount);
    }

    [Fact]
    public async Task CycleDetectionAndMissingExecutorBehavior_AreHandledCleanly()
    {
        var controller = new FlowController();
        controller.Validator.Options.PreventCycles = false;

        var a = new NodeModel { Id = "a", Type = "unregistered" };
        var aOut = a.AddPort(PortType.Output, PortAlignment.Right);
        var aIn = a.AddPort(PortType.Input, PortAlignment.Left);

        var b = new NodeModel { Id = "b", Type = "unregistered" };
        var bIn = b.AddPort(PortType.Input, PortAlignment.Left);
        var bOut = b.AddPort(PortType.Output, PortAlignment.Right);

        controller.AddNode(a, recordHistory: false);
        controller.AddNode(b, recordHistory: false);

        // Acyclic first -> MissingExecutorBehavior.Fail
        controller.AddEdge(new EdgeModel { Id = "e1", SourceNodeId = "a", SourcePortId = aOut.Id, TargetNodeId = "b", TargetPortId = bIn.Id }, recordHistory: false);

        await using var failEngine = new FlowExecutionEngine(
            controller,
            new NodeExecutorRegistry(),
            new FlowExecutionOptions { MissingExecutorBehavior = MissingExecutorBehavior.Fail });

        var failSummary = await failEngine.RunAllAsync();
        Assert.Equal(ExecutionRunStatus.Failed, failSummary.Status);
        Assert.Equal(["a"], failSummary.FailedNodeIds);

        // Introduce cycle a -> b -> a
        controller.AddEdge(new EdgeModel { Id = "e2", SourceNodeId = "b", SourcePortId = bOut.Id, TargetNodeId = "a", TargetPortId = aIn.Id }, recordHistory: false);

        var cycleSummary = await failEngine.RunAllAsync();
        Assert.Equal(ExecutionRunStatus.CycleDetected, cycleSummary.Status);
        Assert.NotNull(cycleSummary.CycleNodeIds);
        Assert.Equal(2, cycleSummary.CycleNodeIds!.Count);
    }
}
