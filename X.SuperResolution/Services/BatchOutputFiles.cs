using X.SuperResolution.Model;

namespace X.SuperResolution.Services;

internal sealed class BatchOutputFiles
{
    internal sealed record Destination(string BasePath, string Path);

    private readonly Lock _gate = new();
    private readonly HashSet<string> _inputs = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _reserved = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _directory;
    private readonly string _suffix;
    private readonly string _format;
    private readonly bool _overwrite;

    public BatchOutputFiles(IEnumerable<TaskItem> queue, string directory, string suffix, string format, bool overwrite)
    {
        _directory = directory;
        _suffix = suffix;
        _format = format;
        _overwrite = overwrite;
        foreach (var item in queue)
        {
            _inputs.Add(Path.GetFullPath(item.Path));
            if (item.CompletedOutputPath != null)
            {
                _reserved.Add(item.CompletedOutputPath);
            }
        }
    }

    public void ProtectInputs(IEnumerable<TaskItem> imported)
    {
        lock (_gate)
        {
            foreach (var item in imported)
            {
                _inputs.Add(Path.GetFullPath(item.Path));
            }
        }
    }

    public Dictionary<TaskItem, Destination> Reserve(IEnumerable<TaskItem> pending, CancellationToken token)
    {
        var paths = new Dictionary<TaskItem, Destination>();
        foreach (var item in pending)
        {
            token.ThrowIfCancellationRequested();
            var stem = Path.GetFileNameWithoutExtension(item.Path) + _suffix;
            var basePath = Path.Combine(_directory, $"{stem}.{_format}");
            lock (_gate)
            {
                var previous = item.CompletedOutputPath;
                var canReusePrevious = previous != null &&
                    string.Equals(item.CompletedOutputBasePath, basePath, StringComparison.OrdinalIgnoreCase) &&
                    !_inputs.Contains(previous) && !Directory.Exists(previous) && (_overwrite || !File.Exists(previous));
                var path = canReusePrevious ? previous : ReserveAvailablePath(basePath, token);
                paths.Add(item, new Destination(basePath, path));
            }
        }

        return paths;
    }

    public string Publish(string temporaryPath, Destination destination, CancellationToken token)
    {
        lock (_gate)
        {
            var path = destination.Path;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (!_inputs.Contains(path) && !Directory.Exists(path))
                {
                    try
                    {
                        File.Move(temporaryPath, path, _overwrite);
                        return path;
                    }
                    catch (IOException ex) when (Directory.Exists(path) ||
                        (!_overwrite && ((ex.HResult & 0xffff) is 80 or 183 || File.Exists(path))))
                    {
                        // Another process claimed the name after it was reserved.
                    }
                }

                path = ReserveAvailablePath(destination.BasePath, token);
            }
        }
    }

    private string ReserveAvailablePath(string basePath, CancellationToken token)
    {
        var path = basePath;
        var stem = Path.GetFileNameWithoutExtension(basePath);
        for (var index = 2; ; index++)
        {
            token.ThrowIfCancellationRequested();
            if (!_reserved.Contains(path) && !_inputs.Contains(path) && !Directory.Exists(path) &&
                (_overwrite || !File.Exists(path)))
            {
                _reserved.Add(path);
                return path;
            }

            path = Path.Combine(_directory, $"{stem}_{index}.{_format}");
        }
    }
}
