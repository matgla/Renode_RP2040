ENTRY(ram_entry)
SECTIONS
{
    . = 0x20010000;
    .text : { KEEP(*(.entry)) *(.text*) *(.rodata*) *(.data*) }
    . = 0x20020000;
    .bss (NOLOAD) : { *(.bss.0results) *(.bss*) *(COMMON) }
    __stack_top = 0x20030000;
}
