#define _DARWIN_C_SOURCE
#include <dlfcn.h>
#include <mach-o/dyld.h>
#include <limits.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

typedef int32_t (*hostfxr_main_startupinfo_fn)(
    const int argc,
    const char **argv,
    const char *host_path,
    const char *dotnet_root,
    const char *app_path);

static int fail(const char *message)
{
    fprintf(stderr, "Fast Image Viewer: %s\n", message);
    return 126;
}

int main(int argc, char **argv)
{
    char executable[PATH_MAX];
    uint32_t executableLength = (uint32_t)sizeof(executable);
    if (_NSGetExecutablePath(executable, &executableLength) != 0)
        return fail("could not determine launcher path");

    char resolvedExecutable[PATH_MAX];
    if (realpath(executable, resolvedExecutable) == NULL)
        return fail("could not resolve launcher path");

    char *macOSDirectory = strdup(resolvedExecutable);
    if (macOSDirectory == NULL)
        return fail("out of memory");
    char *slash = strrchr(macOSDirectory, '/');
    if (slash == NULL) {
        free(macOSDirectory);
        return fail("invalid launcher path");
    }
    *slash = '\0';

    char *contentsDirectory = strdup(macOSDirectory);
    if (contentsDirectory == NULL) {
        free(macOSDirectory);
        return fail("out of memory");
    }
    slash = strrchr(contentsDirectory, '/');
    if (slash == NULL) {
        free(macOSDirectory);
        free(contentsDirectory);
        return fail("invalid app bundle layout");
    }
    *slash = '\0';

    char runtimeDirectory[PATH_MAX];
    char hostfxrPath[PATH_MAX];
    char appPath[PATH_MAX];
    if (snprintf(runtimeDirectory, sizeof(runtimeDirectory), "%s/Resources/runtime", contentsDirectory) >= (int)sizeof(runtimeDirectory) ||
        snprintf(hostfxrPath, sizeof(hostfxrPath), "%s/libhostfxr.dylib", runtimeDirectory) >= (int)sizeof(hostfxrPath) ||
        snprintf(appPath, sizeof(appPath), "%s/FastImageViewer.dll", runtimeDirectory) >= (int)sizeof(appPath)) {
        free(macOSDirectory);
        free(contentsDirectory);
        return fail("app bundle path is too long");
    }

    // The current macOS multi-file self-contained publish places hostfxr at
    // the runtime root, beside the app assembly.
    if (access(hostfxrPath, R_OK) != 0) {
        fprintf(stderr, "Fast Image Viewer: missing %s\n", hostfxrPath);
        free(macOSDirectory);
        free(contentsDirectory);
        return 126;
    }

    void *hostfxr = dlopen(hostfxrPath, RTLD_NOW | RTLD_LOCAL);
    if (hostfxr == NULL) {
        fprintf(stderr, "Fast Image Viewer: could not load %s: %s\n", hostfxrPath, dlerror());
        free(macOSDirectory);
        free(contentsDirectory);
        return 126;
    }
    dlerror();
    hostfxr_main_startupinfo_fn run = (hostfxr_main_startupinfo_fn)dlsym(hostfxr, "hostfxr_main_startupinfo");
    const char *symbolError = dlerror();
    if (run == NULL || symbolError != NULL) {
        fprintf(stderr, "Fast Image Viewer: hostfxr entry point unavailable: %s\n",
                symbolError != NULL ? symbolError : "unknown error");
        dlclose(hostfxr);
        free(macOSDirectory);
        free(contentsDirectory);
        return 126;
    }

    // hostfxr preserves the original argv (including Finder's document-open
    // paths) and loads the managed entry point in this process.
    int result = run(argc, (const char **)argv, resolvedExecutable, runtimeDirectory, appPath);
    dlclose(hostfxr);
    free(macOSDirectory);
    free(contentsDirectory);
    return result;
}
