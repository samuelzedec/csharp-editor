namespace Csharp.Editor.Core.Workspace;

public enum ServerStatus
{
    Stopped = 0,
    Starting,
    LoadingProjects,
    Ready,
    Error,
}