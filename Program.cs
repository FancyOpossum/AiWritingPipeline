using LlmTornado;
using LlmTornado.Agents;
using LlmTornado.Chat;
using LlmTornado.Chat.Models;
using LlmTornado.Code;

public enum ReviewStatus
{
    Unknown,
    Ready,
    Revise
}

public class EditorialReview
{
    public ReviewStatus Status { get; set; } = ReviewStatus.Unknown;
    public string Rationale { get; set; } = "";
    public List<string> RevisionTasks { get; set; } = new();
}

class Program
{
    static async Task Main()
    {
        // Setup API to point to LM Studio local server
        TornadoApi api = new TornadoApi(
            new Uri("http://127.0.0.1:1234"),
            string.Empty,
            LLmProviders.OpenAi);

        TornadoAgent writer = CreateWriterAgent(api);
        TornadoAgent editor = CreateEditorAgent(api);

        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine("================================================");
        Console.WriteLine("   AI WRITING PIPELINE: WRITER & EDITOR        ");
        Console.WriteLine("================================================");
        Console.ResetColor();

        while (true)
        {
            Console.Write("\nEnter a writing task (or type '/exit'): ");
            string? task = Console.ReadLine();

            if (string.IsNullOrWhiteSpace(task) || task.Equals("/exit", StringComparison.OrdinalIgnoreCase))
                break;

            string currentDraft = await GenerateDraftAsync(writer, task);
            int round = 1;
            int maxRounds = 3;
            bool isApproved = false;

            while (round <= maxRounds && !isApproved)
            {
                PrintSectionHeader($"ROUND {round}: DRAFT", ConsoleColor.Yellow);
                Console.WriteLine(currentDraft);

                EditorialReview review = await ReviewDraftAsync(editor, task, currentDraft);

                PrintSectionHeader($"ROUND {round}: EDITOR REVIEW", ConsoleColor.Magenta);
                Console.WriteLine($"STATUS: {review.Status}");
                Console.WriteLine($"RATIONALE: {review.Rationale}");

                if (review.Status == ReviewStatus.Ready)
                {
                    isApproved = true;
                }
                else
                {
                    if (review.RevisionTasks.Count > 0)
                    {
                        Console.WriteLine("REVISION TASKS:");
                        foreach (string item in review.RevisionTasks) Console.WriteLine($"- {item}");
                    }

                    if (round < maxRounds)
                    {
                        Console.WriteLine("\nSending back to Writer for revisions...");
                        currentDraft = await ReviseDraftAsync(writer, currentDraft, review);
                        round++;
                    }
                    else
                    {
                        Console.WriteLine("\n[Max revision rounds reached]");
                        break;
                    }
                }
            }

            PrintSectionHeader("FINAL APPROVED DRAFT", ConsoleColor.Green);
            Console.WriteLine(currentDraft);
            Console.WriteLine("\n" + new string('-', 50));
        }
    }

    static void PrintSectionHeader(string title, ConsoleColor color)
    {
        Console.ForegroundColor = color;
        Console.WriteLine($"\n--- {title} ---");
        Console.ResetColor();
    }

    static TornadoAgent CreateWriterAgent(TornadoApi api)
    {
        return new TornadoAgent(
            client: api,
            model: new ChatModel("google/gemma-3-4b"),
            name: "Writer",
            instructions: """
            You are a professional writing assistant specializing in educational content for beginners.
            Your goal is to produce clear, concise, and engaging prose.
            When writing:
            1. Use an encouraging tone.
            2. Use short paragraphs.
            3. Ensure technical terms are explained simply.
            Output ONLY the draft content. Do not include introductory remarks like 'Here is your draft'.
            """
        );
    }

    static TornadoAgent CreateEditorAgent(TornadoApi api)
    {
        return new TornadoAgent(
            client: api,
            model: new ChatModel("google/gemma-3-4b"),
            name: "Editor",
            instructions: """
            You are a strict Senior Editor. You evaluate drafts for clarity, accuracy, and tone.
            You must be critical. If a draft is missing examples or is too wordy, mark it REVISE.

            You MUST respond in this EXACT format:
            STATUS: [READY or REVISE]
            RATIONALE: [One sentence explaining why]
            REVISION TASKS:
            - [Task 1]
            - [Task 2]
            - [Task 3]

            If STATUS is READY, leave the REVISION TASKS section empty.
            """
        );
    }

    static async Task<string> GenerateDraftAsync(TornadoAgent writer, string task)
    {
        Conversation conv = await writer.Run($"Task: {task}");
        return GetLastAssistantText(conv);
    }

    static async Task<string> ReviseDraftAsync(TornadoAgent writer, string currentDraft, EditorialReview review)
    {
        string feedback = string.Join(" ", review.RevisionTasks);
        Conversation conv = await writer.Run(
            $"Current Draft: {currentDraft}\n\nFeedback from Editor: {feedback}\n\nPlease provide the updated draft.");
        return GetLastAssistantText(conv);
    }

    static async Task<EditorialReview> ReviewDraftAsync(TornadoAgent editor, string task, string draft)
    {
        Conversation conv = await editor.Run($"Task: {task}\nDraft: {draft}");
        return ParseReview(GetLastAssistantText(conv));
    }

    static EditorialReview ParseReview(string response)
    {
        var review = new EditorialReview();
        var lines = response.Split('\n');
        bool inTasks = false;

        foreach (var line in lines)
        {
            if (line.StartsWith("STATUS:", StringComparison.OrdinalIgnoreCase))
            {
                var val = line.Replace("STATUS:", "").Trim();
                if (val.Contains("READY", StringComparison.OrdinalIgnoreCase)) review.Status = ReviewStatus.Ready;
                else if (val.Contains("REVISE", StringComparison.OrdinalIgnoreCase)) review.Status = ReviewStatus.Revise;
            }
            else if (line.StartsWith("RATIONALE:", StringComparison.OrdinalIgnoreCase))
            {
                review.Rationale = line.Replace("RATIONALE:", "").Trim();
            }
            else if (line.StartsWith("REVISION TASKS:", StringComparison.OrdinalIgnoreCase))
            {
                inTasks = true;
            }
            else if (inTasks && line.Trim().StartsWith("-"))
            {
                review.RevisionTasks.Add(line.Trim().TrimStart('-').Trim());
            }
        }
        return review;
    }

    static string GetLastAssistantText(Conversation conversation) =>
        conversation.Messages.LastOrDefault(m => m.Role == ChatMessageRoles.Assistant)?.Content?.Trim() ?? "";
}