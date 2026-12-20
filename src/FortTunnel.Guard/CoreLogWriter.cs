using System;
using System.IO;
using System.Text;

namespace FortTunnel.Guard;

internal sealed class CoreLogWriter : IDisposable
{
    private readonly object _gate = new();
    private readonly string _path;
    private readonly long _maxBytes;
    private readonly int _retainedFiles;
    private FileStream? _stream;
    private StreamWriter? _writer;
    private long _bytesWritten;
    private bool _disposed;

    public CoreLogWriter(string path, long maxBytes, int retainedFiles)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("core log path is empty", nameof(path));
        }
        if (maxBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxBytes));
        }
        if (retainedFiles < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(retainedFiles));
        }

        _path = Path.GetFullPath(path);
        _maxBytes = maxBytes;
        _retainedFiles = retainedFiles;
        OpenCurrentFile();
    }

    public void WriteLine(string line)
    {
        lock (_gate)
        {
            if (_disposed || _writer is null)
            {
                return;
            }

            string text = line + Environment.NewLine;
            long size = Encoding.UTF8.GetByteCount(text);
            if (_bytesWritten > 0 && _bytesWritten + size > _maxBytes)
            {
                Rotate();
            }

            _writer.Write(text);
            _bytesWritten += size;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            CloseCurrentFile();
        }
    }

    private void OpenCurrentFile()
    {
        string? directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _stream = new FileStream(
            _path,
            FileMode.Append,
            FileAccess.Write,
            FileShare.ReadWrite | FileShare.Delete);
        _bytesWritten = _stream.Length;
        _writer = new StreamWriter(_stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        {
            AutoFlush = true,
        };
    }

    private void CloseCurrentFile()
    {
        _writer?.Dispose();
        _writer = null;
        _stream?.Dispose();
        _stream = null;
    }

    private void Rotate()
    {
        CloseCurrentFile();

        if (_retainedFiles == 0)
        {
            if (File.Exists(_path))
            {
                File.Delete(_path);
            }
            OpenCurrentFile();
            return;
        }

        string oldest = _path + "." + _retainedFiles;
        if (File.Exists(oldest))
        {
            File.Delete(oldest);
        }
        for (int index = _retainedFiles; index >= 2; index--)
        {
            string source = _path + "." + (index - 1);
            string destination = _path + "." + index;
            if (File.Exists(source))
            {
                File.Move(source, destination);
            }
        }
        if (File.Exists(_path))
        {
            File.Move(_path, _path + ".1");
        }

        OpenCurrentFile();
    }
}
