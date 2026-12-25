/* For tests only, not part of the contract with the app: the same engine with
 * all of its files (settings, soundboard) below `data_directory`, and no log. */
#pragma once
#include <wchar.h>

#include "somike_engine.h"
#ifdef __cplusplus
extern "C"
#endif
SomikeEngine* __cdecl somike_create_for_test(SomikeEventFn on_event, void* context,
                                             const wchar_t* data_directory);
