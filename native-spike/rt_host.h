#ifndef RT_HOST_H
#define RT_HOST_H
#include <stdint.h>

typedef uint64_t (*arm_fn_t)(uint64_t,uint64_t,uint64_t,uint64_t,uint64_t,uint64_t,uint64_t,uint64_t,uint64_t);

extern _Thread_local uint64_t g_sp, g_tp;
extern _Thread_local uint64_t g_r1,g_r2,g_r3,g_r4,g_r5,g_r6,g_r7;
extern _Thread_local uint64_t g_v0l,g_v0h,g_v1l,g_v1h,g_v2l,g_v2h,g_v3l,g_v3h;
extern _Thread_local uint64_t g_val[8], g_vah[8];

uint64_t rt_get_sp(void);
void rt_set_sp(uint64_t v);
uint64_t rt_get_tp(void);
void rt_set_tp(uint64_t v);

void arm_register_batch(const uint64_t *addrs, arm_fn_t *fns, int n);

uint64_t call_arm(uint64_t addr,
    uint64_t a0, uint64_t a1, uint64_t a2, uint64_t a3, uint64_t a4, uint64_t a5, uint64_t a6, uint64_t a7, uint64_t a8,
    uint64_t vl0, uint64_t vh0, uint64_t vl1, uint64_t vh1, uint64_t vl2, uint64_t vh2, uint64_t vl3, uint64_t vh3,
    uint64_t vl4, uint64_t vh4, uint64_t vl5, uint64_t vh5, uint64_t vl6, uint64_t vh6, uint64_t vl7, uint64_t vh7);

#endif
