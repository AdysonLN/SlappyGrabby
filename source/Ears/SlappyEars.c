// SlappyEars.dll: what's done to a stretch of sound when you're drunk or high. What, and how much, is all decided in RpHearing.cs;
// here it's only carried out. It's not C# because the game's own sound goes through it: that's on a thread that can't wait, and
// anything in C# has to, whenever .NET tidies up its memory.
// It asks nothing of Windows and nothing of a C library, takes no memory of its own, holds no locks. Build.ps1 makes it.
#include <stdint.h>
#include <xmmintrin.h>
#if defined(_WIN32)
#define OUT __declspec(dllexport)
int _fltused = 0;
// (the two a compiler may ask for by itself. There's no C library here)
__attribute__((used, no_builtin)) void* memcpy(void* to, const void* from, uint64_t n) { void* was = to; __asm__ volatile("rep movsb" : "+D"(to), "+S"(from), "+c"(n) : : "memory"); return was; }
__attribute__((used, no_builtin)) void* memset(void* to, int with, uint64_t n) { void* was = to; __asm__ volatile("rep stosb" : "+D"(to), "+c"(n) : "a"(with) : "memory"); return was; }
#else
#define OUT __attribute__((visibility("default")))
#endif
#define ROOM 32768                 // (moments kept: 0.68 s at 48 kHz)
#define BLOCK 32
typedef float v8 __attribute__((vector_size(32)));
typedef float v8u __attribute__((vector_size(32), aligned(4)));

// As RpHearing.Numbers in C#, in the same order: all of them floats.
typedef struct {
    float deep[3], hz[3];                              // three slow waves the sound's late by: seconds, times a second
    float second, again, gain_second, gain_again;      // a second one a moment later; said again further off: seconds, how loud
    float feeds, dark, thin, low, dip, muffle;         // ...how much of it comes round again, how dull, how thin; the ears; speech
    float hollow, turn_l[4], turn_r[4], turn_c[4];     // the hollow: how much, and where on the left, the right, in the middle
    float wide, left, right, all;                      // how wide; how much each side, all of it
} numbers;
enum { COUNT = sizeof(numbers) / 4 };

typedef struct {
    float ring[ROOM * 8];
    v8 low1, low2, mid1, mid2, dark, deep, a[4], b[4], made[BLOCK];
    numbers want, now;
    float rate, mix, holds, less, mid_g, mid_d, late, second, again;
    float phase[3];
    double heard;                                      // (how much sound's been through, in seconds: against the UI's clock)
    volatile double told; double told_was; float unasked;   // (unasked: how long the UI's said nothing)
    int32_t at; int64_t since;
    volatile int32_t on, rests; int32_t begun, fresh;
} ears;

static inline float clampf(float x, float a, float b) { return x < a ? a : x > b ? b : x; }
static inline float maxf(float a, float b) { return a > b ? a : b; }
static inline float minf(float a, float b) { return a < b ? a : b; }
static inline float absf(float x) { return x < 0 ? -x : x; }
static inline float rootf(float x) { return _mm_cvtss_f32(_mm_sqrt_ss(_mm_set_ss(x))); }
static inline v8 all(float x) { return (v8){ x, x, x, x, x, x, x, x }; }
// sin(2 pi x), x from 0 to 1: off by less than one in a million
static inline float turn(float x) { x -= x > .5f ? 1 : 0; float s = x < 0 ? -1 : 1; x = absf(x); if(x > .25f) x = .5f - x; float y = x * 6.28318531f, z = y * y; return s * y * (1 + z * (-.166666667f + z * (.00833333310f + z * (-.000198408757f + z * 2.7526e-6f)))); }

static void nothing(ears* e) {
    e->since = 0; e->begun = e->fresh = 0; e->mix = 0; e->holds = .02f; e->less = 1; e->late = e->second = e->again = 0;
    v8 o = all(0); e->low1 = e->low2 = e->mid1 = e->mid2 = e->dark = e->deep = o; for(int i = 0; i < 4; i++) e->a[i] = e->b[i] = o;
}

OUT int32_t ears_size(void) { return sizeof(ears); }
OUT int32_t ears_numbers(void) { return COUNT; }
// at: a place of that size, all zeros, on a border of 64. mid_g: tan(pi * 1000 / rate)
OUT void ears_begin(ears* e, float rate, float mid_g) {
    nothing(e); e->rate = rate; e->mid_g = mid_g; e->mid_d = 1 / (1 + 2 * 1.55f * mid_g + mid_g * mid_g); e->phase[0] = .1f; e->phase[1] = .6f; e->phase[2] = .3f; e->rests = 1;
}
// The UI's thread, every frame. One number after the other: whatever's half told is gone over to slowly anyway
OUT void ears_want(ears* e, const float* n, int32_t on, double clock) {
    volatile float* to = (volatile float*)&e->want;
    for(int i = 0; i < COUNT; i++) to[i] = n[i];
    e->told = clock;
    __atomic_store_n(&e->on, on, __ATOMIC_SEQ_CST);
    if(on) __atomic_store_n(&e->rests, 0, __ATOMIC_SEQ_CST);
}
OUT int32_t ears_rests(ears* e) { return __atomic_load_n(&e->rests, __ATOMIC_SEQ_CST); }

static inline v8 back(const ears* e, int n) { if(n >= e->since) return all(0); return *(const v8*)&e->ring[((e->at - n) & (ROOM - 1)) * 8]; }
#define GO(x) (was.x + (now.x - was.x) * g)

// Interleaved, in place. first: the channel of a frame that goes first (16 channels: two of these, one for each half)
OUT void ears_process(ears* e, float* sound, int32_t frames, int32_t channels, int32_t first) {
    if(e->rests || !sound || frames <= 0) return;
    int here = channels - first; if(here <= 0) return; if(here > 8) here = 8;
    // (numbers too small to matter take a processor a hundred times as long: they're nought here. Put back after)
    unsigned was_csr = _mm_getcsr(); _mm_setcsr(was_csr | 0x8040);
    // nothing's been through for a while: what was said before that isn't said again now
    double ahead = e->told - e->heard;
    if(ahead > .3) { e->since = 0; e->heard = e->told; }
    // (a second without a word from the UI - a cutscene, a loading screen, something stuck: it fades out by itself, till it's told again)
    if(e->told != e->told_was) { e->told_was = e->told; e->unasked = 0; } else if(e->unasked < 10) e->unasked += frames / e->rate;
    int on = e->on && e->unasked < 1;
    e->heard += frames / (double)e->rate + (e->told - e->heard) * .001;
    const v8 half = all(.5f);
    for(int from = 0; from < frames; from += BLOCK) {
        int n = frames - from < BLOCK ? frames - from : BLOCK;
        float step = n / e->rate, by = 1.0f / n;
        // gone over to in a tenth of a second: the UI only says so once a frame
        if(!e->begun) {                                // (from the sound as it is)
            e->now = e->want; e->now.deep[0] = e->now.deep[1] = e->now.deep[2] = e->now.gain_second = e->now.gain_again = e->now.feeds = e->now.dip = e->now.muffle = e->now.hollow = 0;
            e->now.wide = e->now.left = e->now.right = e->now.all = 1;
        }
        numbers was = e->now, now = was;
        float k = step / (.10f + step);
        for(int i = 0; i < COUNT; i++) { float w = ((volatile float*)&e->want)[i]; float* x = (float*)&now + i; if(w == w && w > -1e6f && w < 1e6f) *x += (w - *x) * k; if(absf(*x - w) < 1e-6f) *x = w; }
        float mix_was = e->mix; e->mix = clampf((on ? 1 : 0), e->mix - step / .3f, e->mix + step / .3f);
        float late = 0;
        for(int i = 0; i < 3; i++) { e->phase[i] += now.hz[i] * step; if(e->phase[i] >= 1) e->phase[i] -= 1; if(!(e->phase[i] >= 0 && e->phase[i] < 1)) e->phase[i] = 0; late += now.deep[i] * (1 + turn(e->phase[i])); }
        late = clampf(late, 0, .3f) * e->rate;
        float second = clampf(now.second, 0, .3f) * e->rate + late, again = clampf(now.again, 0, .6f) * e->rate;
        if(!e->begun) { e->late = 0; e->second = second; e->again = again; e->begun = 1; }
        // (never more than one in twenty faster or slower: whatever's asked for, the pitch doesn't squeal)
        float most = .05f * n, late_was = e->late, second_was = e->second, again_was = e->again;
        e->late += clampf(late - e->late, -most, most); e->second += clampf(second - e->second, -most, most); e->again += clampf(again - e->again, -most, most);
        // (one and its second don't add up straight: as loud together as the one was)
        float calms_was = 1 / rootf(1 + was.gain_second * was.gain_second + was.gain_again * was.gain_again), calms = 1 / rootf(1 + now.gain_second * now.gain_second + now.gain_again * now.gain_again);
        int round = channels == 16, hollow = was.hollow > 0 || now.hollow > 0;
        v8 turns[4]; for(int i = 0; i < 4; i++) { float c = now.turn_c[i], l = round ? c : now.turn_l[i], r = round ? c : now.turn_r[i]; turns[i] = (v8){ l, r, c, c, l, r, l, r }; }
        float lw = was.left, rw = was.right, l = now.left, r = now.right; if(round) lw = rw = l = r = 1;
        v8 side_was = (v8){ lw, rw, 1, 1, lw, rw, lw, rw } * all(was.all), side = (v8){ l, r, 1, 1, l, r, l, r } * all(now.all);
        v8 low = all(now.low), dull = all(now.dark), thin = all(now.thin), mg = all(e->mid_g), md = all(e->mid_d), mr2 = all(2 * 1.55f), top = all(0), top_in = all(0), odd = all(0);
        for(int i = 0; i < n; i++) {
            float* p = sound + (from + i) * channels + first; float g = (i + 1) * by;
            v8 x; if(here == 8) x = *(v8u*)p; else { x = all(0); for(int c = 0; c < here; c++) x[c] = p[c]; }
            // (it begins in the middle of a sound: let in over 30 ms, or its echo would begin with a click)
            v8 in = x; if(e->fresh < 1440) in = x * all(e->fresh++ * (1 / 1440.0f));
            *(v8*)&e->ring[e->at * 8] = in + (e->dark - e->deep) * all(GO(feeds));
            if(e->since < ROOM) e->since++;
            // as late as it is: between two moments, by the four round it. Not late at all: the moment itself
            float f = late_was + (e->late - late_was) * g; int b = (int)f; f -= b; v8 y;
            if(f == 0) y = back(e, b);
            else {
                v8 c0 = back(e, b), c1 = back(e, b + 1), c2 = back(e, b + 2), newer = b > 0 ? back(e, b - 1) : c0, vf = all(f);
                v8 m0 = half * (c1 - newer), m1 = half * (c2 - c0), df = c1 - c0;
                y = c0 + vf * (m0 + vf * (df * all(3) - m0 * all(2) - m1 + vf * (m0 + m1 - df * all(2))));
            }
            float gs = GO(gain_second), ga = GO(gain_again);
            if(gs > 0) { f = second_was + (e->second - second_was) * g; b = (int)f; f -= b; v8 c0 = back(e, b); y += (c0 + (back(e, b + 1) - c0) * all(f)) * all(gs); }
            if(ga > 0) { f = again_was + (e->again - again_was) * g; b = (int)f; f -= b; v8 c0 = back(e, b); e->dark += (c0 + (back(e, b + 1) - c0) * all(f) - e->dark) * dull; e->deep += (e->dark - e->deep) * thin; y += (e->dark - e->deep) * all(ga); }   // (no bass in it: that would only drone)
            else e->dark = e->deep = all(0);
            y *= all(calms_was + (calms - calms_was) * g);
            // speech: a wide dip
            v8 hp = (y - (mr2 + mg) * e->mid1 - e->mid2) * md, v1 = mg * hp, bp = v1 + e->mid1; e->mid1 = bp + v1; v8 v2 = mg * bp, lp = v2 + e->mid2; e->mid2 = lp + v2;
            y -= bp * mr2 * all(GO(dip));
            // the ears
            e->low1 += (y - e->low1) * low; e->low2 += (e->low1 - e->low2) * low;
            y += (e->low2 - y) * all(GO(muffle));
            // the hollow: four turns in a row, over the sound itself
            if(hollow) { v8 z = y; for(int s = 0; s < 4; s++) { v8 q = e->a[s] + (e->b[s] - z) * turns[s]; e->a[s] = z; e->b[s] = q; z = q; } float u = GO(hollow); y = (y + z * all(u)) * all(1 / rootf(1 + u * u)); }
            // how wide, and which side
            float wide = round ? 1 : GO(wide);
            if(wide != 1) { v8 swap = __builtin_shufflevector(y, y, 1, 0, 2, 3, 5, 4, 7, 6), m = (y + swap) * half; y = m + (y - m) * all(wide); }
            y *= side_was + (side - side_was) * all(g);
            e->made[i] = y;
            top = __builtin_elementwise_max(top, __builtin_elementwise_abs(y)); top_in = __builtin_elementwise_max(top_in, __builtin_elementwise_abs(x)); odd += (y - y) + (x - x);   // (not a number, or endless: that isn't nought)
            e->at = (e->at + 1) & (ROOM - 1);
        }
        // never louder than it has been without: what's over that is held down
        float peak = 0, peak_in = 0; int fine = 1;
        for(int c = 0; c < here; c++) { float a = top[c], b = top_in[c]; fine &= a < 64 && b < 64 && odd[c] == 0; peak = maxf(peak, a); peak_in = maxf(peak_in, b); }
        if(!fine) { nothing(e); continue; }            // (something came in wrong: it goes out as it came, and this begins again)
        e->holds = maxf(peak_in, e->holds * (1 - step / 2.5f));
        float less_was = e->less, less_to = peak > e->holds && peak > 1e-5f ? e->holds / peak : 1;
        e->less = less_to < e->less ? less_to : e->less + (less_to - e->less) * (step / (.6f + step));
        for(int i = 0; i < n; i++) {
            float* p = sound + (from + i) * channels + first; float g = (i + 1) * by, h = e->less < less_was ? minf(1, i * .25f) : g;
            v8 y = e->made[i] * all(less_was + (e->less - less_was) * h); float much = mix_was + (e->mix - mix_was) * g;
            if(here == 8) { v8 x = *(v8u*)p; *(v8u*)p = x + (y - x) * all(much); } else for(int c = 0; c < here; c++) p[c] += (y[c] - p[c]) * much;
        }
        e->now = now;
        if(e->mix <= 0 && !e->on) {
            nothing(e); __atomic_store_n(&e->rests, 1, __ATOMIC_SEQ_CST);
            if(__atomic_load_n(&e->on, __ATOMIC_SEQ_CST)) __atomic_store_n(&e->rests, 0, __ATOMIC_SEQ_CST); else break;   // (asked for again just now: it goes on)
        }
    }
    _mm_setcsr(was_csr);
}

// ---- the seat on the game's own equalizer (RpGameSound.cs puts it there). The game calls these two as if they were the equalizer's
typedef struct { float* sound; int32_t other, frames, channels; } piece;
typedef uint8_t (*skips_fn)(void*); typedef void (*run_fn)(void*, piece*);
enum { SKIPS = 2, RUN = 5 };
static struct { void* volatile effect; void** volatile was; ears* volatile one; ears* volatile two; volatile int32_t live; } seats[2];
static volatile int32_t inside;

OUT void seat_take(int32_t i, void* effect, void** was, ears* one, ears* two) { seats[i].live = 0; __sync_synchronize(); seats[i].was = was; seats[i].one = one; seats[i].two = two; seats[i].effect = effect; __sync_synchronize(); seats[i].live = 1; }
// (what it was stays known: a call may be on its way in still, and the game's own does it then)
OUT void seat_leave(int32_t i) { seats[i].live = 0; __sync_synchronize(); }
OUT int32_t seat_inside(void) { return __atomic_load_n(&inside, __ATOMIC_SEQ_CST); }

static int seat_of(void* effect) { return seats[1].effect == effect ? 1 : 0; }
// The game asks whether to leave its equalizer out: not while we're on it
OUT uint8_t seat_skips(void* effect) {
    __atomic_fetch_add(&inside, 1, __ATOMIC_SEQ_CST);
    int i = seat_of(effect); uint8_t skip = seats[i].live ? 0 : ((skips_fn)seats[i].was[SKIPS])(effect);
    __atomic_fetch_sub(&inside, 1, __ATOMIC_SEQ_CST); return skip;
}
// Its own work first - left out if it would have been. Then ours, over the same piece
OUT void seat_run(void* effect, piece* p) {
    __atomic_fetch_add(&inside, 1, __ATOMIC_SEQ_CST);
    int i = seat_of(effect); void** was = seats[i].was;
    if(!((skips_fn)was[SKIPS])(effect)) ((run_fn)was[RUN])(effect, p);
    if(seats[i].live && p && p->sound && p->frames > 0 && p->frames <= 8192 && (p->channels == 2 || p->channels == 8 || p->channels == 16)) {
        ears_process(seats[i].one, p->sound, p->frames, p->channels, 0);
        if(p->channels == 16) ears_process(seats[i].two, p->sound, p->frames, 16, 8);
    }
    __atomic_fetch_sub(&inside, 1, __ATOMIC_SEQ_CST);
}
