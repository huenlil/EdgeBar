using System.Text.Json;

namespace EdgeBar.Core.Agents;

public static class CommandCodeMod
{
    public const string FileName = "edgebar.ts";
    public const string Marker = "// EdgeBar mod for Command Code";

    public static readonly AgentPlugin Plugin = new(Marker, Text);

    public static string Text(string cliPath) => Marker + "\n" + Template.Replace("__CLI__", JsonSerializer.Serialize(cliPath)).ReplaceLineEndings("\n");

    private const string Template = """
        // Managed by app settings (Notices › AI coding tools); disabling hooks removes this file.
        import { spawn } from "node:child_process"

        const CLI = __CLI__
        const ARGS = ["hook", "claude", "--name", "Command Code", "--id", "commandcode"]

        // Hands one event to edgebar-cli and gives back what it prints.
        function hook(input) {
          return new Promise((resolve) => {
            let out = ""
            let child
            try {
              child = spawn(CLI, ARGS, { windowsHide: true, stdio: ["pipe", "pipe", "ignore"] })
            } catch {
              resolve("")
              return
            }
            child.stdout.on("data", (data) => { out += data })
            child.on("error", () => resolve(""))
            child.on("close", () => resolve(out))
            child.stdin.on("error", () => {})
            child.stdin.end(JSON.stringify(input))
          })
        }

        export default function (cmd) {
          let session = ""

          const send = (event, more) => session ? hook({ session_id: session, cwd: cmd.cwd, hook_event_name: event, ...more }) : Promise.resolve("")

          // Parse hookSpecificOutput from CLI reply.
          const answer = async (event, more) => {
            try { return JSON.parse(await send(event, more)).hookSpecificOutput } catch { return undefined }
          }

          cmd.hooks({
            onSessionStart: ({ source, sessionId }) => {
              if (sessionId) session = sessionId
              if (source !== "reload") void send("SessionStart")
            },
            onSessionEnd: ({ reason }) => {
              if (reason === "reload") return
              void send("SessionEnd")
              session = ""
            },
            transformInput: ({ text }) => {
              void send("UserPromptSubmit", { prompt: text })
              return undefined
            },
            onStop: ({ lastAssistantText }) => {
              void send("Stop", { last_assistant_message: lastAssistantText })
              return undefined
            },
            onPermissionRequest: async ({ toolName, input, description, isSafetyPrompt }) => {
              if (isSafetyPrompt) return undefined
              const reply = await answer("PermissionRequest", { tool_name: toolName, tool_input: { description, ...(input || {}) } })
              const behavior = reply && reply.decision && reply.decision.behavior
              return behavior === "allow" || behavior === "deny" ? behavior : undefined
            },
            beforeToolCall: async ({ toolName, input }) => {
              if (toolName !== "ask_user_question") return undefined
              const reply = await answer("PreToolUse", { tool_name: "AskUserQuestion", tool_input: input })
              const answers = reply && reply.updatedInput && reply.updatedInput.answers
              if (!answers) return undefined
              const lines = ((input && input.questions) || []).filter((q) => answers[q.question]).map((q) => q.question + " → " + answers[q.question])
              if (lines.length === 0) return undefined
              return { result: [{ type: "text", text: lines.join("\n") + "\n\nContinue with the user's answers in mind." }] }
            }
          })

          cmd.on("run_start", (event) => { if (!session && event && event.sessionId) session = event.sessionId })
          cmd.on("tool_running", () => { void send("PostToolUse") })
          cmd.on("interrupted", () => { void send("Stop", { status: "aborted" }) })
          cmd.on("run_error", () => { void send("Stop", { status: "error" }) })
        }
        """;
}
