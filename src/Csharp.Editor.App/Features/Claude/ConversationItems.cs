using System.Windows.Input;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Csharp.Editor.Core.Agent;

namespace Csharp.Editor.App.Features.Claude;

/// <summary>Entrada da conversa no painel.</summary>
internal abstract partial class ConversationItem : ObservableObject;

internal sealed partial class UserMessageItem(string text, IReadOnlyList<string> context) : ConversationItem
{
    public string Text { get; } = text;

    /// <summary>Rótulos do contexto que foi junto (arquivo aberto, seleção).</summary>
    public IReadOnlyList<string> Context { get; } = context;

    /// <summary>Escrita durante uma resposta: vai quando ela terminar.</summary>
    [ObservableProperty]
    public partial bool IsQueued { get; set; }
}

internal sealed partial class AssistantMessageItem : ConversationItem
{
    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    /// <summary>O bloco terminou: o próximo texto é outra entrada.</summary>
    public bool IsCompleted { get; set; }
}

internal enum ToolState
{
    Running,
    Succeeded,
    Failed,

    /// <summary>Recusada pelo usuário: não é falha.</summary>
    Refused,
}

/// <summary>Ação do Claude na linha do tempo: um verbo, um alvo e, expandida, o resultado.</summary>
internal sealed partial class ToolItem(string id, string verb, string? target, string? filePath, bool isNested) : ConversationItem
{
    private const int MaxOutput = 6_000;

    public string Id { get; } = id;
    public string Verb { get; } = verb;
    public string? Target { get; } = target;
    public string? FilePath { get; } = filePath;

    /// <summary>Feita por um subagente.</summary>
    public bool IsNested { get; } = isNested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning), nameof(IsFailed), nameof(IsSucceeded))]
    public partial ToolState State { get; set; }

    public bool IsRunning => State == ToolState.Running;
    public bool IsSucceeded => State == ToolState.Succeeded;
    public bool IsFailed => State == ToolState.Failed;

    /// <summary>O usuário recusou; o Claude Code ainda vai devolver isso como erro da ferramenta.</summary>
    public bool IsRefused { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOutput))]
    public partial string? Output { get; private set; }

    public bool HasOutput => !string.IsNullOrWhiteSpace(Output);

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [RelayCommand]
    private void Toggle() => IsExpanded = !IsExpanded && HasOutput;

    public void Finish(bool isError, string? output)
    {
        Output = output is { Length: > MaxOutput } ? string.Concat(output.AsSpan(0, MaxOutput), "\n…") : output;
        State = IsRefused ? ToolState.Refused : isError ? ToolState.Failed : ToolState.Succeeded;
    }
}

internal sealed class NoticeItem(string text, bool isError) : ConversationItem
{
    public string Text { get; } = text;
    public bool IsError { get; } = isError;
}

/// <summary>Cartão que espera uma decisão do usuário. Resolvido, encolhe para uma linha.</summary>
internal abstract partial class DecisionItem : ConversationItem
{
    private readonly TaskCompletionSource<AgentPermissionDecision> _decision = new();

    public Task<AgentPermissionDecision> Decision => _decision.Task;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPending))]
    public partial string? Outcome { get; private set; }

    public bool IsPending => Outcome is null;

    [ObservableProperty]
    public partial string Comment { get; set; } = string.Empty;

    protected void Resolve(AgentPermissionDecision decision, string outcome)
    {
        if (!IsPending)
            return;

        Outcome = outcome;
        _decision.TrySetResult(decision);
    }

    /// <summary>O Claude parou de esperar (turno interrompido ou processo encerrado).</summary>
    public void Cancel()
    {
        if (!IsPending)
            return;

        Outcome = "Cancelado";
        _decision.TrySetCanceled();
    }

    [RelayCommand]
    private void Deny() => Resolve(new AgentPermissionDecision.Deny(DenyReason.For(Comment)), "Recusado");
}

/// <summary>Comando do terminal ou outra ferramenta que pede aprovação, com o texto exato.</summary>
internal sealed partial class ActionApprovalItem(string title, string? description, string content, Action rememberForSession) : DecisionItem
{
    public string Title { get; } = title;
    public string? Description { get; } = description;
    public string Content { get; } = content;

    [RelayCommand]
    private void Allow() => Resolve(AgentPermissionDecision.Allowed, "Permitido");

    [RelayCommand]
    private void AllowForSession()
    {
        rememberForSession();
        Resolve(AgentPermissionDecision.Allowed, "Permitido nesta conversa");
    }
}

internal sealed partial class PlanApprovalItem(string plan) : DecisionItem
{
    public string Plan { get; } = plan;

    [RelayCommand]
    private void Approve() => Resolve(AgentPermissionDecision.Allowed, "Plano aprovado");
}

internal sealed partial class QuestionsItem : DecisionItem
{
    public QuestionsItem(IReadOnlyList<AgentQuestion> questions)
    {
        Questions = [.. questions.Select(question => new QuestionViewModel(question))];
        foreach (var question in Questions)
            question.Changed += SubmitCommand.NotifyCanExecuteChanged;
    }

    public IReadOnlyList<QuestionViewModel> Questions { get; }

    private bool CanSubmit() => Questions.All(question => question.Answer.Length > 0);

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private void Submit()
    {
        var answers = Questions.ToDictionary(question => question.Text, question => question.Answer, StringComparer.Ordinal);
        Resolve(new AgentPermissionDecision.Answer(answers), string.Join(" · ", answers.Values));
    }
}

internal sealed partial class QuestionViewModel : ObservableObject
{
    public QuestionViewModel(AgentQuestion question)
    {
        (Text, Header, AllowsMultiple) = (question.Text, question.Header, question.AllowsMultiple);
        Options = [.. question.Options.Select(option => new QuestionOptionViewModel(option.Label, option.Description, Select))];
    }

    public string Text { get; }
    public string? Header { get; }
    public bool AllowsMultiple { get; }
    public IReadOnlyList<QuestionOptionViewModel> Options { get; }

    public event Action? Changed;

    /// <summary>Resposta escrita, no lugar das opções.</summary>
    [ObservableProperty]
    public partial string Other { get; set; } = string.Empty;

    public string Answer => Other.Trim() is { Length: > 0 } other
        ? other
        : string.Join(", ", Options.Where(option => option.IsSelected).Select(option => option.Label));

    partial void OnOtherChanged(string value) => Changed?.Invoke();

    private void Select(QuestionOptionViewModel selected)
    {
        if (AllowsMultiple)
        {
            selected.IsSelected = !selected.IsSelected;
        }
        else
        {
            foreach (var option in Options)
                option.IsSelected = option == selected;
        }

        Changed?.Invoke();
    }
}

internal sealed partial class QuestionOptionViewModel : ObservableObject
{
    public QuestionOptionViewModel(string label, string? description, Action<QuestionOptionViewModel> select) =>
        (Label, Description, Select) = (label, description, new RelayCommand(() => select(this)));

    public string Label { get; }
    public string? Description { get; }
    public ICommand Select { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}