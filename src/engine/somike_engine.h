/* C ABI between the audio engine (somike_engine.dll, C++) and the WinUI app.
 * Messages are UTF-8 JSON; see docs/engine-contract.md. */
#pragma once
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
#define SOMIKE_ENGINE_ABI 1u
typedef struct SomikeEngine SomikeEngine;
/* Called on the engine thread. `json` is only valid during the call. Must not block. */
typedef void(__cdecl* SomikeEventFn)(const char* json, void* context);
uint32_t __cdecl somike_abi_version(void);
/* Starts the engine thread. NULL on failure. */
SomikeEngine* __cdecl somike_create(SomikeEventFn on_event, void* context);
/* Queues one command; callable from any thread. 0 = rejected (engine closing or oversized). */
int32_t __cdecl somike_post(SomikeEngine* engine, const char* json);
/* Stops live audio, saves settings, joins the thread. No callback runs after it returns. */
void __cdecl somike_destroy(SomikeEngine* engine);
#ifdef __cplusplus
}
#endif
