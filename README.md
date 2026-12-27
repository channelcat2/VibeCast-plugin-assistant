# Assistant for VibeCast

A plugin for [VibeCast](https://github.com/channelcat2/VibeCast) that helps you find something to watch, listen to or play. Say "give me a christmas vibe" to your remote, and Claude, ChatGPT, Gemini or Grok answers on the screen with things you can start.

**[How to use it](https://channelcat2.github.io/VibeCast/assistant.html)** · [Get VibeCast](https://channelcat2.github.io/VibeCast/)

Add it under **Settings > Plugins**. It needs an account of your own with one of the services: a key, or for ChatGPT the plan you may have.

When what you want comes down to one thing, such as "play that film with the volleyball", it starts it. Most answers take one request to the service: it names titles, and VibeCast looks each of them up while it shows them.

## What it can do, and what it can't

The service gets a few tools, all in `src/Toolbox.cs`: look for titles, videos and games, suggest films for a mood, show a row of cards, open or queue one of them, and use the player of what is on: find a scene, go there and back, and choose the quality, subtitles, sound or speed. Only what one of the tools has found can be shown or opened, so a suggestion is never invented. It can also look through the library and get downloads ready for a plugin such as Reelhound, but only the person can start them, with a button or a plain yes that is recognised on the PC. It can't buy, delete, change any other setting or write to anybody, whatever a website tells it.

Answers are read aloud with a natural voice that is made on the PC. Its files (350 MB) are downloaded once, from Hugging Face, the first time they are needed.

With Gemini, and with one of the models of ChatGPT, it can also send the recording of your voice instead of only the words. That is off until you turn it on. During a film or an episode you can ask "who is that?" or "what did they just say?", or say "skip to the part where they find the boat" and "make it better quality".

It can also write popups that VibeCast shows over what plays, at the right moment: a drinking game, facts, what is different from another version, a running tally, effects and sounds. All of the subtitles are read once before, also while they are off, so that the rules of a game go by what is really said. Then they are written a part at a time, and change when the person asks for it. What VibeCast hears by itself, such as the words of a rule, costs no request.

The name of the open app goes along with each question, so that it is searched first. What was watched and what is on the screen are only sent after the person has turned that on. Pictures of films from their own Plex have a switch of their own, which is off too. Keys and sign-ins are encrypted for the Windows user, and are never logged.

- The ChatGPT plan is used through OpenAI's own [Sign in with ChatGPT](https://developers.openai.com/siwc/quickstart).
- Anthropic and Google don't offer such a sign-in to apps like this one, so there it is a key.

## Working on it

| | |
| --- | --- |
| `src/Talk.cs` | One conversation: asks, runs the tools, asks again |
| `src/Minds` | How each service wants to be asked |
| `src/Popping.cs` | Popups while something plays: what is wished for, when they are written, and how they change |
| `src/Batch.cs` | Downloads that are offered together, and how far they are |
| `src/Wording.cs` | What is a wish, and what stays a search |
| `src/Screens` | What one sees |

```powershell
..\VibeCast\tools\sdk.ps1 .        # lib/, what VibeCast offers to plugins
dotnet test tests
python tools\standin.py 8099       # answers like any of the services, with prepared lines and without a key
$env:VIBECAST_ASSISTANT = 'http://127.0.0.1:8099'   # VibeCast asks that one instead
```

The voice is [Kokoro](https://huggingface.co/hexgrad/Kokoro-82M) (Apache-2.0), run by [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) (Apache-2.0) with ONNX Runtime (MIT) and [eSpeak NG](https://github.com/espeak-ng/espeak-ng) (GPL-3.0-or-later).
