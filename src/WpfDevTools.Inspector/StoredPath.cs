using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Data;

namespace WpfDevTools.Inspector;

internal sealed record PathSegment(string Member, string State, string? Accessor);
internal sealed record PathResolution(string State, bool? UsingFallback, IReadOnlyList<PathSegment> Segments);

// Inspect existing WPF path slots only. A descriptor is not a value, and the
// current source may differ from the input of the last transfer (OneTime).
internal static class StoredPath
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic |
        BindingFlags.Public | BindingFlags.DeclaredOnly;
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic |
        BindingFlags.Public | BindingFlags.DeclaredOnly;
    private static readonly PathResolution Unknown = new("Unavailable", null, []);
    private static readonly Lazy<Layout?> Storage = new(FindLayout);
    internal static Func<BindingExpressionBase, bool>? FallbackReader => Storage.Value?.UsingFallback;

    internal static PathResolution Read(BindingExpression binding, string path, bool? active)
    {
        if (active == false || binding.ParentBinding.IsAsync ||
            binding.Status is not (BindingStatus.Active or BindingStatus.PathError or BindingStatus.UpdateTargetError))
            return Unknown;
        try
        {
            var members = path.Split('.');
            if (Storage.Value is not { } layout ||
                layout.Worker.GetValue(binding) is not { } worker || worker.GetType() != layout.Clr ||
                layout.PathWorker.GetValue(worker) is not { } current ||
                current.GetType() != layout.PathWorker.FieldType ||
                layout.Slots.GetValue(current) is not Array slots || slots.Length != members.Length)
                return Unknown;

            var result = new PathSegment[members.Length];
            bool stopped = false;
            for (int i = 0; i < members.Length; i++)
            {
                if (stopped)
                {
                    result[i] = new(members[i], "Unconfirmed", null);
                    continue;
                }
                var slot = slots.GetValue(i);
                var item = layout.Item.GetValue(slot);
                if (item is WeakReference weak)
                    item = weak.GetType() == typeof(WeakReference) ? weak.Target : null;
                // The next slot may retain a previous accessor after an ancestor
                // failed. A NullDataItem alone cannot explain why the path failed.
                bool missing = ReferenceEquals(item, layout.Missing);
                bool unsupported = item == null || ReferenceEquals(item, layout.StaticSource) ||
                    ReferenceEquals(item, BindingOperations.DisconnectedSource) ||
                    ReferenceEquals(item, DependencyProperty.UnsetValue) ||
                    layout.View.GetValue(slot) != null || layout.Arguments.GetValue(slot) != null;
                string? kind = missing || unsupported ? null : layout.Info.GetValue(slot) switch
                {
                    DependencyProperty => "DependencyProperty",
                    PropertyInfo => "PropertyInfo",
                    PropertyDescriptor => "PropertyDescriptor",
                    _ => null
                };
                stopped = kind == null;
                string state = !stopped ? "AccessorPresent" :
                    missing && !unsupported && binding.Status == BindingStatus.PathError ? "Unresolved" : "Unconfirmed";
                result[i] = new(members[i], state, kind);
            }
            return new("Stored", layout.UsingFallback(binding), result);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
        {
            return Unknown;
        }
    }

    // No reflection against application types. Only immutable framework metadata
    // and framework sentinels are retained across calls.
    private sealed record Layout(Type Clr, FieldInfo Worker, FieldInfo PathWorker, FieldInfo Slots,
        FieldInfo Item, FieldInfo Info, FieldInfo View, FieldInfo Arguments, object Missing,
        object StaticSource, Func<BindingExpressionBase, bool> UsingFallback);

    private static Layout? FindLayout()
    {
        var expression = typeof(BindingExpression);
        var wpf = expression.Assembly;
        if (wpf.GetName().Version?.Major != 10 ||
            wpf.GetType("MS.Internal.Data.ClrBindingWorker") is not { } clr ||
            wpf.GetType("MS.Internal.Data.PropertyPathWorker") is not { } path ||
            path.GetNestedType("SourceValueState", BindingFlags.NonPublic) is not { IsValueType: true } slot ||
            expression.GetField("_worker", Instance) is not { } worker || worker.FieldType != clr.BaseType ||
            clr.GetField("_pathWorker", Instance) is not { } pathWorker || pathWorker.FieldType != path ||
            path.GetField("_arySVS", Instance) is not { } slots || slots.FieldType != slot.MakeArrayType() ||
            slot.GetField("item", Instance) is not { } item || item.FieldType != typeof(object) ||
            slot.GetField("info", Instance) is not { } info || info.FieldType != typeof(object) ||
            slot.GetField("collectionView", Instance) is not { } view || view.FieldType != typeof(ICollectionView) ||
            slot.GetField("args", Instance) is not { } args || args.FieldType != typeof(object[]) ||
            Sentinel("NullDataItem") is not { } missing || Sentinel("StaticSource") is not { } staticSource ||
            typeof(BindingExpressionBase).GetProperty("UsingFallbackValue", Instance)?.GetMethod
                is not { IsVirtual: false } fallback || fallback.ReturnType != typeof(bool)) return null;
        return new(clr, worker, pathWorker, slots, item, info, view, args, missing, staticSource,
            fallback.CreateDelegate<Func<BindingExpressionBase, bool>>());

        object? Sentinel(string name) => expression.GetField(name, Static) is { IsInitOnly: true } field &&
            field.FieldType == typeof(object) ? field.GetValue(null) : null;
    }
}
