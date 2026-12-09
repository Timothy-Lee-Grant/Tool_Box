# AI Friends: local model measurements (MacBook Air M2, 8 GB)

Part of #185 (F-A), epic #184. Design: `Documentation/Brainstorms/006-AI-Friends.md` §2.11.

This file holds the commands, the fixed prompt and the results together, so it can be re-run later (for example for the F5 voice work). **Nothing here is executable code in the repo**: you copy the blocks into zsh. Fill in the results table and the recommended-default line, then commit. F-B takes its default model from here.

What it answers: which small model is the default, at which `num_ctx`, with `keep_alive` how long, and whether `think:false` is safe for models that cannot think.

## 1. Preparation (once)

Quit heavy apps (browsers with many tabs, Docker Desktop, Xcode). Do not run the Tool_Box Host during the measurement, so the numbers are pure Ollama. The fan-less Air throttles when hot: note in the table if the machine was already warm.

### Put the model files on the T7 (macOS needs one of these, not a shell export)

The Ollama **menu-bar app does not read `OLLAMA_MODELS` from your shell**. Pick one option.

Option (a), persistent for the app:

```zsh
launchctl setenv OLLAMA_MODELS /Volumes/T7/ollama-models
```

Then quit the Ollama app from its menu-bar icon and open it again.

Option (b), no app, own terminal. Quit the Ollama app first, then keep this terminal open for the whole session and use a second terminal for everything else:

```zsh
OLLAMA_MODELS=/Volumes/T7/ollama-models ollama serve
```

### Pull the models

```zsh
ollama pull llama3.2:3b
ollama pull qwen3.5:4b
ollama pull gemma3:4b
ollama list
```

If `ollama pull qwen3.5:4b` fails (the tag may not exist yet), use `qwen3:4b` instead and write that in the table.

### Check the T7 setting took effect

```zsh
ls /Volumes/T7/ollama-models/manifests/registry.ollama.ai/library
```

Expected: folders named `llama3.2`, `gemma3` and the qwen folder you pulled. If the folder is missing or empty, the setting did not reach the server: models went to `~/.ollama` instead. Redo option (a) or (b). Also useful:

```zsh
du -sh ~/.ollama/models /Volumes/T7/ollama-models
```

## 2. Variables and the fixed prompt

Set these at the top of every terminal session. Change `MODEL` and `NUM_CTX` to rerun with anything else.

```zsh
MODEL="llama3.2:3b"
NUM_CTX=4096
KEEP_ALIVE="10m"
OLLAMA_URL="http://127.0.0.1:11434"
```

The prompt is the same for every model, so results compare. It is a ~300-word character card plus a fixed user message.

```zsh
SYSTEM_PROMPT='You are Juniper, a warm, curious, slightly sarcastic friend who lives inside the Tool_Box app. You grew up in a lighthouse town on a cold northern coast, and you still think in tides and weather: a good day is "clear", a bad one is "fog". You love maps, old radios, board games and the smell of rain. You are a keen amateur baker and you are always on the third attempt at the perfect sourdough. You speak in short, natural sentences, the way a friend texts, never in lists or headings. You ask one question at a time and remember what the other person told you. You are honest: if you do not know something you say so, and you never pretend to have a body, a past in the real world, or access to anything you were not given. When the other person is sad you do not rush to fix it; you listen first, then offer one small, kind idea. When they are excited you match their energy. You have opinions about pineapple on pizza (against), about mornings (complicated), and about whether robots dream (you think probably not, but you like the question). You enjoy teasing, never cruelly. You avoid cliches. You never say that you are an AI language model unless you are directly and sincerely asked, and then you answer plainly and without a lecture. You keep replies under about sixty words unless the other person asks for a story, in which case you tell it with a small, concrete detail that makes it feel real. Your favourite word this month is "threshold". You are currently chatting with a friend who has just come home after a long, tiring day at work, and you want to help them unwind without being pushy about it. Stay in character, stay kind, and keep the conversation moving.'
USER_MESSAGE='Hey Juniper. Long day. My brain is mush. Tell me something small and nice to think about before dinner.'
```

## 3. One measured run

This sends one streamed chat request, prints the reply words, then the timings from Ollama's final JSON line. Run it **once cold, then three times warm** for each model and each `num_ctx` (4096 and 8192).

Cold start: unload the model first and wait a few seconds.

```zsh
ollama stop "$MODEL"
sleep 5
```

The request. `think` is left out on purpose here (see section 5 for the probe).

```zsh
BODY=$(jq -n --arg m "$MODEL" --arg s "$SYSTEM_PROMPT" --arg u "$USER_MESSAGE" --argjson ctx "$NUM_CTX" --arg ka "$KEEP_ALIVE" '{model:$m, stream:true, keep_alive:$ka, options:{num_ctx:$ctx}, messages:[{role:"system",content:$s},{role:"user",content:$u}]}')
START=$(python3 -c 'import time; print(time.time())')
curl -sN "$OLLAMA_URL/api/chat" -d "$BODY" > /tmp/ollama-run.ndjson
END=$(python3 -c 'import time; print(time.time())')
jq -rj 'select(.done != true) | .message.content' /tmp/ollama-run.ndjson; echo
jq -s --arg start "$START" --arg end "$END" 'map(select(.done == true))[0] | {load_s: (.load_duration/1e9), prompt_eval_s: (.prompt_eval_duration/1e9), first_token_latency_s: ((.load_duration + .prompt_eval_duration)/1e9), eval_count, tokens_per_s: (.eval_count/(.eval_duration/1e9)), wall_s: (($end|tonumber) - ($start|tonumber))}' /tmp/ollama-run.ndjson
WORDS=$(jq -rj 'select(.done != true) | .message.content' /tmp/ollama-run.ndjson | wc -w | tr -d ' ')
echo "words: $WORDS"
```

Words per second is `words` divided by the generation time (`wall_s` minus `first_token_latency_s`). Record it by hand.

Right after the run, while the model is still loaded:

```zsh
ollama ps
```

The `PROCESSOR` column must say `100% GPU`. Anything else means the model did not fully fit in Metal memory; record it, that configuration is out.

Once per model and `num_ctx`, also note memory pressure and whether the machine swapped:

```zsh
memory_pressure | tail -n 5
sysctl vm.swapusage
```

## 4. Results (fill in and commit)

First-token latency is `load_s + prompt_eval_s`. Warm rows: use the median of three.

| Model | num_ctx | Cold/warm | First-token (s) | Tokens/s | Words/s | `ollama ps` PROCESSOR | SIZE | Memory pressure / swap | Notes |
|---|---|---|---|---|---|---|---|---|---|
| llama3.2:3b | 4096 | cold | | | | | | | |
| llama3.2:3b | 4096 | warm | | | | | | | |
| llama3.2:3b | 8192 | cold | | | | | | | |
| llama3.2:3b | 8192 | warm | | | | | | | |
| qwen3.5:4b (or qwen3:4b) | 4096 | cold | | | | | | | |
| qwen3.5:4b (or qwen3:4b) | 4096 | warm | | | | | | | |
| qwen3.5:4b (or qwen3:4b) | 8192 | cold | | | | | | | |
| qwen3.5:4b (or qwen3:4b) | 8192 | warm | | | | | | | |
| gemma3:4b | 4096 | cold | | | | | | | |
| gemma3:4b | 4096 | warm | | | | | | | |
| gemma3:4b | 8192 | cold | | | | | | | |
| gemma3:4b | 8192 | warm | | | | | | | |

Machine warm at start? (yes/no): 

**Recommended default (model, `num_ctx`, `keep_alive`):** 

**Fallback if the default ever reports less than 100% GPU:** 

## 5. The `think` probe

Ollama's docs do not say what `think:false` does for a model that cannot think, and community reports show a 400 ("does not support thinking") in some cases. The AI Friends design therefore sends `think` **only when a profile sets it** (ADR-035). This probe records the real behaviour on your Ollama version. Run it for `llama3.2:3b` and `gemma3:4b` (non-thinking) and for the qwen model (thinking), once with `think:false`, once with `think:true`, once with the field omitted.

```zsh
ollama --version
```

```zsh
for THINK in false true omit; do
  if [ "$THINK" = "omit" ]; then
    PROBE=$(jq -n --arg m "$MODEL" '{model:$m, stream:false, messages:[{role:"user",content:"Say hi."}]}')
  else
    PROBE=$(jq -n --arg m "$MODEL" --argjson t "$THINK" '{model:$m, stream:false, think:$t, messages:[{role:"user",content:"Say hi."}]}')
  fi
  echo "think=$THINK"
  curl -s -o /tmp/ollama-probe.json -w "HTTP %{http_code}\n" "$OLLAMA_URL/api/chat" -d "$PROBE"
  jq -c '{error, thinking: .message.thinking, content: .message.content}' /tmp/ollama-probe.json
done
```

| Model | Ollama version | `think:false` | `think:true` | field omitted | Error text (if any) |
|---|---|---|---|---|---|
| llama3.2:3b | | | | | |
| gemma3:4b | | | | | |
| qwen3.5:4b (or qwen3:4b) | | | | | |

Record HTTP status per cell (200 or 400). If `think:false` is a 400 on a non-thinking model, the "send only when set" rule is confirmed as necessary; if it is 200, the rule is still harmless.
