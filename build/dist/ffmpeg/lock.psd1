@{
    Version = '8.1.3'
    Tag = 'n8.1.3'
    Commit = '1041abdc962f4cc4f394aa8de9dc5236c0c3b9e7'
    SigningKey = 'FCF986EA15E6E293A5644F10B4322F04D67658D8'
    ToolchainCommit = 'b00934e5a47f4cb9c096d47c9eee488730994c67' # w64devkit v2.11.0
    Toolchain = 'w64devkit-x64-2.11.0.7z.exe'
    Assembler = 'nasm-2.16.03-win64.zip'
    Sources = @('ffmpeg-8.1.3.tar.xz', 'ffmpeg-8.1.3.tar.xz.asc', 'gcc-16.2.0.tar.xz',
        'mingw-w64-v14.0.0.tar.bz2', 'w64devkit-b00934e5.tar.gz')
    Inputs = @{
        'ffmpeg-8.1.3.tar.xz' = @('https://ffmpeg.org/releases/ffmpeg-8.1.3.tar.xz',
            '7138d28c96d9d3e3af4ee3d8cad72741f8ffb40da90c1112235dea3ecd3178a3')
        'ffmpeg-8.1.3.tar.xz.asc' = @('https://ffmpeg.org/releases/ffmpeg-8.1.3.tar.xz.asc',
            '5f2880c7fea01f8694d30cb9d06362f77241ee67ce5926b157a226b18f08a538')
        'w64devkit-x64-2.11.0.7z.exe' = @('https://github.com/skeeto/w64devkit/releases/download/v2.11.0/w64devkit-x64-2.11.0.7z.exe',
            '54c2bb9962e8a30c8270e34c5efc3d5fee579f53087fa7d435b95fbba2af7b2b')
        'nasm-2.16.03-win64.zip' = @('https://www.nasm.us/pub/nasm/releasebuilds/2.16.03/win64/nasm-2.16.03-win64.zip',
            '3ee4782247bcb874378d02f7eab4e294a84d3d15f3f6ee2de2f47a46aa7226e6')
        # Exact GCC/MinGW source digests from the pinned toolchain's Dockerfile.
        'gcc-16.2.0.tar.xz' = @('https://ftp.gnu.org/gnu/gcc/gcc-16.2.0/gcc-16.2.0.tar.xz',
            'e6738e29597f733270731aa90600f37ffdc045079dfc27ec7e8192cc81085c3e')
        'mingw-w64-v14.0.0.tar.bz2' = @('https://downloads.sourceforge.net/project/mingw-w64/mingw-w64/mingw-w64-release/mingw-w64-v14.0.0.tar.bz2',
            '6eaf921d9eb987d3820b364ea9775bc19b965ec81490b6fdd716526c28e1995c')
        'w64devkit-b00934e5.tar.gz' = @('https://codeload.github.com/skeeto/w64devkit/tar.gz/b00934e5a47f4cb9c096d47c9eee488730994c67',
            '2d15964f476723adbf2064a9adb464d0c7cff28f5cfff287de4eacbdc2233381')
    }
    Payload = @{
        'media/avcodec-62.dll' = '684e4f1171b9dea09fb411b42edf4e88178bb3bfe8a7b66246054b4e32f43176'
        'media/avformat-62.dll' = '5d9490ac3c9484cea7e5bd66a09aef62992c023f89fa62268a9cb5837de46f79'
        'media/avutil-60.dll' = '6fc925d24a9629a1b93b1296de9374a26a5746d67021baa521c8da62b2a55bbb'
        'media/swresample-6.dll' = '7ea1d34dd0df9105bb0ab1575c7f1a3bc7fd453a1478e6cc8640635cf23a310a'
        'media/swscale-9.dll' = '1247c08efcbb556ad7d6e85530300e6e7f61c37f47ae9178b1513da08b44c322'
        'licenses/ffmpeg/COPYING.LGPLv2.1' = '246041b6ecf9bc32d718a62c57877c78b5eb397b6467e74ed7ae2626ab189c30'
        'licenses/ffmpeg/LICENSE.md' = '2e1d16c72fd74e12063776371da757322f8b77589386532f4fd8634bde7de1af'
        'licenses/ffmpeg/COPYING.MinGW-w64-runtime.txt' = 'ecff91ddb5799c8b79a4bdb576921b9c3e2989783fd1944527e8eb9b41a5ff5f'
        'licenses/ffmpeg/COPYING.RUNTIME' = '9d6b43ce4d8de0c878bf16b54d8e7a10d9bd42b75178153e3af6a815bdc90f74'
        'licenses/ffmpeg/build.txt' = '9a00ed3d4ff7de625bcf92f085dd13c098b597cb4c23dc769e32d062c60c000a'
        'licenses/ffmpeg/embedded-NOTICES.txt' = '3268c2a91ddd8946e7232b1d699ee77441cc7a6d3bc663afd77f84b109a95227'
    }
}
