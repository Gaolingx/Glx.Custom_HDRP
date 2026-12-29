# 大模型生成Rust比CPP可读性更好的原因

## 🧑‍💻 User

为什么咱感觉llm写的rust很好看，cpp就非常恶心（可读性非常烂但是又可以实现功能，自带防御性编程）

---
## 😀 默认助手 (7)

# 一句话结论

你的感觉不是错觉，但它主要不是因为“Rust 语法更好看”，而是因为两件事叠加：**LLM 是风格平均值的采样器，Rust 的风格均值是干净的，C++ 的均值是混血的；再加上“防御性”在 Rust 里被类型系统隐藏起来，在 C++ 里则全变成了可见的脚手架。**

---

## 1. 训练数据的“年龄分层”不对称

| | Rust | C++ |
|---|---|---|
| 语言年龄 | ~10 年 | 40+ 年 |
| 语料构成 | 几乎全是 2018 后的现代代码，跑过 `rustfmt` + `clippy` | 1995–2025 的沉积层：C-with-classes、MFC、Win32、Boost 模板地狱、GCC 2.95 风格、现代 C++20 |
| 分布形状 | **单峰** | **多峰** |

Rust 生态没有真正意义上的“史前风格”——2015 版之前的 Rust 长得跟现在也差不多，而且被 `rustfmt` 强行统一了。C++ 的语料里，同一个概念有十几个时代的写法并存。

LLM 在多峰分布上采样，结果就是在几个峰之间插值：于是你会看到**同一个文件里**既有裸指针 `User* p` 又有 `std::shared_ptr<User>`，既有 `size_t` 又有 `int` 又有 `uint32_t`，既有 `throw` 又有返回 `bool`，既有 `m_data` 又有 `pBuffer`。这个混合体语法上合法、能编译，视觉上是灾难。这就是“恶心”的主要来源——不是丑，是**不一致**。

## 2. C++ 没有“唯一正确写法”，Rust 有

C++ 的错误处理至少六套并存：异常、`errno`、返回 `bool` + 出参、`std::optional`、`std::expected`、`absl::Status` / `boost::outcome`。所有权五套并存：裸指针、`unique_ptr`、`shared_ptr`、COM 引用计数、`gsl::span` 借用。命名四套起步（Google / LLVM / Microsoft / Qt），构建五套起步，连缩进都是槽点。

Rust 几乎只有一套：`Result` + `?` + `match`，`&` / `&mut` / owned，`cargo`，`rustfmt`，`clippy`。

LLM 本质上是“下一个 token 最可能是什么”的采样器。**单峰分布采样出来是干净的，多峰分布采样出来是风格折中。** 这条单独就能解释你 70% 的感受。

## 3. 同样是“防御性编程”，一个藏在类型里，一个摊在屏幕上

这是你感受到的核心点，值得单独拆开。

<details>
<summary><b>C++ 的防御是线性的、可见的、占屏幕的</b></summary>

LLM 生成的 C++ 防御性措施长这样：

- `if (p != nullptr)`、`if (p)`、`if (!ptr) return;`
- `if (i < v.size())`
- `try { ... } catch (const std::exception& e) { std::cerr << e.what(); return {}; }`
- `#ifdef _WIN32`、头文件守卫、`#pragma once`
- `static_assert`、`assert`、`noexcept` 满天飞
- 手写拷贝构造 / 移动构造 / `operator=` / `operator==` / `std::hash` 特化
- `memset(&s, 0, sizeof(s))`、`reinterpret_cast`、C 风格转换
- 满屏 `const auto&`、`std::move`、`std::make_shared`

这些**绝大部分不是逻辑**，是脚手架。它不承载意图，只是在“看起来更安全”。你读代码时每 10 行里只有 1 行在干正事，剩下的都是这类填充物。
</details>

Rust 的防御是**类型系统里的，几乎不可见**：

- 没有 null，所以没有判空
- 可能失败 → 返回 `Result`，`?` 一行传播，不需要 `try/catch`
- 可能不存在 → `Option`，`match`/`if let` 强制处理
- 默认不可变，可变性写进签名（`&mut`）
- 生命周期和别名在编译期由构造机制（borrow checker）检查，不需要运行时检查
- `#[must_use]` 让丢弃结果变警告

**同样的安全等级，Rust 用更少的 token 表达。** C++ 是靠“多写代码”来防，Rust 是靠“改类型”来防。前者的成本是可见的，后者的成本是隐式的。

## 4. 关键：LLM 写的 C++ 防御性经常是“防错了地方”

这点我觉得是你觉得“可读性烂但又能实现功能”的真正原因。它的防御是**装饰性**的：

- 对引用参数判空（引用不可能为空）
- 给根本不会抛的代码套 `catch(...)`（还吞掉异常，错误信息全没了）
- 函数末尾 `return {}` 掩盖失败
- `shared_ptr` 满天飞，所有权完全糊掉，但“不会泄漏，所以看起来安全”

而对真正致命的东西毫无防御：整数溢出、悬垂引用、UB、数据竞争、`std::move` 后使用、迭代器失效。

原因是它的“防御模式”是从 StackOverflow 的 workaround 和 Win32 风格里学来的，不是从静态分析里学来的。所以结果就是：**看起来安全、能跑通 happy path、真出事一样炸**。这就是“自带防御性编程”的来源——它是装饰性的。

### 一个典型对比

```cpp
#include <iostream>
#include <string>
#include <vector>
#include <memory>
#include <stdexcept>
#include <algorithm>
#include <cstdint>

class UserRepository {
public:
    explicit UserRepository(const std::string& conn) : m_conn(conn) {}

    std::vector<std::shared_ptr<User>> findByName(const std::string& name) const {
        std::vector<std::shared_ptr<User>> result;
        try {
            if (name.empty()) {
                return result;
            }
            if (m_conn.empty()) {
                std::cerr << "connection string is empty" << std::endl;
                return result;
            }
            for (const auto& u : m_users) {
                if (u != nullptr && u->name().find(name) != std::string::npos) {
                    result.push_back(std::make_shared<User>(*u));
                }
            }
        } catch (const std::exception& e) {
            std::cerr << "findByName failed: " << e.what() << std::endl;
            return {};
        } catch (...) {
            std::cerr << "unknown error" << std::endl;
            return {};
        }
        return result;
    }

private:
    std::string m_conn;
    std::vector<std::shared_ptr<User>> m_users;
};
```

```rust
pub fn find_by_name(&self, name: &str) -> Result<Vec<User>, DbError> {
    if name.is_empty() {
        return Ok(Vec::new());
    }
    let mut stmt = self.conn.prepare(QUERY)?;
    let rows = stmt.query_map([name], User::from_row)?;
    rows.collect()
}
```

上面 C++ 版本里有 4 层防御，其中 **3 层是假的**：对 `std::string` 判空是业务逻辑不是防御，`m_conn.empty()` 的报错在 `cerr` 里静默丢失，两个 `catch` 把错误全吞了还返回空列表让调用方以为“没结果”。真正的问题（重名、连接失效）反而没处理。而 Rust 版本把失败性写进了返回类型，`?` 传播，调用方必须处理——**信息量更大，代码更短**。

## 5. 声明/样板比例 + include 噪音

Rust 的 `#[derive(Clone, Debug, PartialEq)]` 一行干掉 C++ 三十行 `operator==`/拷贝构造/`std::hash`。LLM 是续写模型，样板会被忠实地续写出来。

另外 LLM 猜 `#include` 的时候经常猜不准就多写，于是文件顶部十几行 include 里有一半是冗余或不存在的（而它自己编造的头文件名字往往“看起来很合理”）。Rust 的 `use` 是模块系统给的，短、有语义，编译器还会告诉你哪个没用。

## 6. 语料“体裁”不对称（这条最容易被忽略）

- C++ 在训练集里大量出现在 **StackOverflow**：问的是“为什么这段 UB 了 / 怎么绕过这个编译错误”，答的是**最小可运行的 hack**。这类语料的功能是“修好”，不是“写好”。
- Rust 大量出现在 **The Book / docs.rs / 官方示例 / 博客**：体裁本身就是“这是惯用写法”。而且 rustdoc 示例是被 `cargo test` 跑过、被 clippy 盯过的。

所以 LLM 从 C++ 学到的是**局部最优 hack**，从 Rust 学到的是**整体惯用法**。这是训练语料体裁的偏差，不是语言本身的。

## 7. “能编译”这个压力在两种语言里完全不一样

生成 C++ 时，任何垃圾都能编过（全 `shared_ptr`、全拷贝、全 `catch`），模型没有压力去收敛结构，于是发散成“能跑的最丑写法”。

生成 Rust 时，粗暴解根本编译不过——`Clone` 满屏会撞借用检查器，`unwrap()` 会撞 `clippy`，`Rc<RefCell<>>` 会显得离谱。约束压力被迫把模型推向惯用路径，最后**反而更简洁**。

---

## 反过来说：LLM 的 Rust 也不干净，LLM 的 C++ 也有能看的时候

- LLM 的 Rust 常见异味：满屏 `.clone()`、`unwrap()`、`Rc<RefCell<>>`、`Box<dyn Any>`、没注释的 `unsafe`、过度 `impl From`、`String::from` 到处写。
- LLM 的 C++ 好看的时候：单文件算法题、现代 C++20/23（`std::ranges` + `std::optional` + `std::expected`）+ 风格被你在 prompt 里锁死。

**你感觉到的“Rust 好看”，很大程度是风格方差小的错觉——不是 Rust 语法更美，是它把“美”从可选变成了默认。**

---

<details>
<summary><b>实操：想让 LLM 写的 C++ 不那么恶心，prompt 里锁什么</b></summary>

1. **显式锁定风格**：C++ 版本、错误处理策略（只说一个，比如“全部用 `std::expected`，禁止异常”）、所有权策略（“裸指针仅用于不拥有”）、命名风格、clang-format 风格。
2. **列黑名单**：禁止 `using namespace std;`、禁止 `catch(...)`、禁止裸 `new`/`delete`、禁止 `(int)` 式转换、禁止对引用判空。模型会立刻收敛。
3. **先要签名再要实现**：让它先给接口/结构/不变量，确认后再填实现，能避免它在实现里即兴发明所有权模型。
4. **加自检项**：“只写契约能保证的防御，不要写装饰性检查；每个 `if` 必须对应一个真实的前置条件违反。”

</details>

---
## 🧑‍💻 User

因为rust主要是麻烦
但语法是很直接的
cpp做一件事有一万种方法
template本身图灵完备
+ 一个关键词在不同context有完全不同的意思
+ 一个stl primitive在不同context/版本有完全不同的意思

实作上 cpp 通常需要依赖团队规范+工具链来选择一个 cpp 子集来使用
我现在都是c-style cpp
class is good, cpp is bad
template只用来做基础泛型
像是vector这种通用容器

---
## 😀 默认助手 (7)

# 你说到关键了：这是“把成本推给作者”和“把成本推给读者”的差别

Rust 的麻烦属于**写的人**承担的成本：生命周期、`?`、没有隐式转换、没有重载、没有默认参数、所有权。你写的时候要改来改去，但读的时候每一行只有一个意思。

C++ 的“一万种方法”属于**读的人**承担的成本：写的人随便选一种（甚至混着选），读的人要现场推断“这是哪一种”。C++ 把歧义当作表达能力，而歧义直接就是可读性的成本。

而 LLM 生成 C++ 时最糟的一点是：**它不知道你团队选了哪个子集**，只能采样所有方言的并集。所以它写出来的东西无论风格还是语义，都是没人会写的那种“平均 C++”。

---

## 关键词多义：最典型的几个例子

| 记号 | 含义 |
|---|---|
| `static` | 存储期、内部链接、类成员、函数内局部常量、`static_assert`、静态初始化顺序问题 |
| `const` | 只读变量、指针指向不可变、指针本身不可变、成员函数承诺、`const&` 绑定临时量、`constexpr` 编译期、`const` 在模板里是偏特化标签 |
| `auto` | 变量推断、返回类型推断、lambda 参数（C++14）、非类型模板参数（C++17）、`decltype(auto)` 的另一种含义 |
| `&` / `&&` | 取地址、左值引用、右值引用、万能引用（`T&&` 在推导上下文）、重载的 `operator&&` |
| `=` | 拷贝初始化、赋值、默认实参、纯虚 `= 0`、`= default`、`= delete` |
| `:` | 继承、成员初始化列表、位域、range-for、标签、三目、作用域 |
| `->` | 成员指针解引用、尾置返回类型、lambda 返回类型、`operator->` 重载 |
| `inline` | 链接提示、内联变量（C++17）、内联命名空间 |
| `using` | using 声明、using 指示、类型别名、`using enum`、基类成员引入 |
| `template` | 类模板、函数模板、变量模板、别名模板、模板模板参数、成员模板、CTAD，以及**消歧关键字** |

最后那个“消歧关键字”才是根本问题：**C++ 不是上下文无关语言，它需要语义信息才能解析。**

```cpp
a < b > c;              // (a < b) > c  还是 a < (b > c) ? 要看 a、b 是否是模板
T::template foo<U>;     // 这里必须写 template，否则解析成 <
T::typename type;       // 这里必须写 typename
foo(bar);               // 变量定义还是函数调用？most vexing parse
```

也就是说，**光看代码读不出代码。** 读 C++ 时需要一边解析一边做类型推导和重载决议，人类没有这个编译器。Rust 虽然也有 `>>`、宏、生命周期这些需要消歧的地方，但它把元编程语法**显式标出来了**（`!`、`<T: Bound>`、`where`），你可以快速识别“这里是元编程”。

---

## `template` 图灵完备的真正代价：元编程和普通代码长得一样

SFINAE、`enable_if`、`void_t`、ADL 这套东西的语法形式和普通 C++ 完全一样。你没法快速区分“这行在做业务”和“这行在做类型体操”。

```cpp
template <typename T, typename = std::enable_if_t<std::is_integral_v<T>>>
auto foo(T x) -> std::enable_if_t<sizeof(T) >= 4, T>;
```

对比 Rust 同类的写法：约束写在 `where` 里，或者干脆用 `trait`，语法位置固定，而且报错信息会指到约束上而不是“candidate template ignored”。

再叠加 `constexpr`（第二门图灵完备语言）、`consteval`、C++26 的 reflection，C++ 现在是**一门语言里塞了三四门互不标注的子语言**。Rust 也有 const eval 和宏，但宏调用有 `!`，const fn 有 `const fn`，语法位置固定。

另外 `#define` 宏在 C++ 里调用点**完全不标记**：

```cpp
max(a, b);   // 函数？宏？取决于这个 TU 里 include 了什么
```

这是 C++ 最反可读性的一个特性，没有之一。Rust 的 `foo!(...)` 至少有标记。

---

## 同一个 `std::` 原语，在不同上下文或版本下语义不同

这部分你的直觉完全准确，找几个最好笑的例子：

```cpp
m[k]                  // std::map：不存在就**插入**一个默认值
v[i]                  // std::vector：越界**直接 UB**，不报错
s[i]                  // std::string：同上
```

三个 `operator[]`，三种完全不同的失败语义，语法一模一样。而 `v.at(i)` 又变成抛异常。

```cpp
std::vector<bool>     // 不是容器，是 bit proxy —— &v[0] 编译不过，泛型代码会炸
```

```cpp
std::move(x)          // 不移动，只是个 static_cast<T&&>
std::forward<T>(x)    // 不转发，只是条件 cast
```

```cpp
std::vector<int> v(10, 0);   // 10 个 0
std::vector<int> v{10, 0};   // {10, 0} 两个元素
```

`{}` 会**抢占**构造函数重载，这是 C++ 里最阴的一个特性，而且 `std::initializer_list` 会让你的构造函数在不知情的情况下被劫持。

```cpp
std::min(a, b)        // 返回 const& —— 传临时量就是悬垂引用
std::async(f)         // 默认 launch policy 由实现定义，可能同步也可能异步
std::atomic<int> x;   // C++20 之前默认初始化，值是未定义的
```

**版本漂移**这块更离谱，因为同一个 API 名字的语义能被标准直接改：

| 原语 | 变化 |
|---|---|
| `std::string` | C++98 的 libstdc++ 是 COW（写时复制，拷贝 O(1)、线程不安全）；C++11 禁了 COW，拷贝变 O(n)。**API 没变，复杂度变了** |
| `std::shared_ptr` | 控制块、`make_shared` 的异常安全性、别名构造函数 |
| `std::result_of` | C++17 弃用 → `std::invoke_result` |
| `std::random_shuffle` | C++14 弃用 → C++17 删除 |
| `std::vector<bool>` | 二十多年了，还在 |
| `std::span` | C++20 才有，之前只有 `gsl::span` 或裸 `(ptr, len)` |
| `std::expected` | C++23 才有 |

还有 ABI 层面的：`std::string` 在 GCC 下**存在两个不兼容的 ABI**（`_GLIBCXX_USE_CXX11_ABI`），同一个符号名、两种内存布局。同一个进程里把两种 `std::string` 连起来会静默崩掉。这种“同一个类型名指的是两个东西”的事在 Rust 里基本不存在。

---

## 你的实作判断是对的，而且这就是工业界的唯一活法

“C-style C++：class is good, cpp is bad，template 只做基础泛型”——这套东西在工程上没有争议，而且有大公司在做：

- **Google C++ Style Guide**：禁异常、禁 RTTI、禁多重继承、限制模板、`-fno-exceptions -fno-rtti`
- **Chromium、LLVM**：同样 `-fno-exceptions -fno-rtti`
- **MISRA C++、JSF AV C++、AUTOSAR C++**：把“子集”写成正式规范

从某种意义上说，**C++ 这门语言在真实项目里的形态，从来都是某个子集**。标准委员会加的很多特性，实际上是给不同人群各自挑一个子集用的。所以“一万种方法”有一部分是设计意图——Bjarne 的“you don't pay for what you don't use”和“more than one way to do it”，在团队层面就变成了“你必须用工具强制选一种”。

而 `class is good` 的实质是：**RAII 是 C++ 唯一一个没有替代品的纯收益特性**。`std::vector`、`std::string`、`std::unique_ptr` 加上析构函数，这套东西是对的，不应该放弃。你放弃的是 overload resolution、隐式转换、异常、ADL、宏、多重继承这些**会让读代码变成解谜**的部分。

<details>
<summary><b>怎么用工具把子集真的锁死（光靠文档一定会烂）</b></summary>

文档会腐烂，CI 不会。建议按这个清单落实：

**编译器/链接器层面**
```bash
-fno-exceptions -fno-rtti
-Werror -Wall -Wextra -Wconversion -Wsign-conversion -Wshadow
-Wold-style-cast           # 逼你用 static_cast
-Wnon-virtual-dtor         # 有虚函数就必须虚析构
-Wextra-semi
-fsanitize=address,undefined   # CI 打开
-D_GLIBCXX_ASSERTIONS          # 给 STL 加断言，不换 ABI
```

**clang-tidy 白名单（而不是黑名单）**
```yaml
Checks: >
  -*,
  bugprone-*,
  cppcoreguidelines-*,
  modernize-*,
  performance-*,
  readability-identifier-naming,
  readability-implicit-bool-conversion,
  readability-braces-around-statements
```
注意 `modernize-*` 会推你用异常/`std::function`/ranges，得逐条 disable 掉你不想要的。

**显式禁掉的东西，用编译期手段而不是人工 review**
```cpp
// 禁止用某个类的办法：把它的构造函数 delete 掉
template <typename T> struct banned;
// 或者
struct no_copy {
    no_copy() = default;
    no_copy(const no_copy&) = delete;
    no_copy& operator=(const no_copy&) = delete;
};
```

**代码规范里的硬性条目**
- 不用 `new`/`delete`，全部 `unique_ptr` 或值语义
- `shared_ptr` 只在跨模块边界出现，且不给业务代码暴露 `shared_ptr<T>`
- 不写 `operator` 重载，除了 `==` 和 `<=>`（且必须 `explicit` 构造）
- 所有构造函数 `explicit`（只有一个参数时）
- 所有函数 `noexcept`、所有成员函数 `const`、所有不丢弃的返回值 `[[nodiscard]]`
- 不用 `std::function`（换成函数指针或模板参数，否则都是隐藏堆分配）
- 不用 `std::endl`，用 `'\n'`
- 禁止 `catch(...)`，禁止 `mutable`，禁止 `friend`
- 只允许 `static_cast`，禁 `reinterpret_cast`/C 风格 cast/`const_cast`

</details>

### 但要说清楚：这个子集救的是可读性，不是内存安全

用了这套子集之后，代码读起来会干净很多，接近“C + RAII + 一个容器库”，但仍有几个地方照样会炸：

- 有符号整数溢出还是 UB
- `operator[]` 越界还是 UB
- `unique_ptr` 的裸 `get()` 传出去，悬垂照样有
- 迭代器失效的规则你必须自己记
- `noexcept` 被违反直接 `std::terminate`

所以 CI 里的 ASan/UBSan 和 `_GLIBCXX_ASSERTIONS` 不是可选项，而是在补子集补不了的课。你保住了可读性，没有保住安全性——想两个都要，Rust 就是那个答案，代价是你说的那个“麻烦”。

---

## 回到最初的问题

LLM 写 C++ 恶心的根源，其实就落在这个子集上：

**LLM 不知道你团队的子集是什么，所以它写的是全 C++ 的并集。**

异常、`shared_ptr`、裸指针、`std::function`、`#define`、`catch(...)`、模板元编程，全都一起上——因为它在训练数据里看到这些风格各自都能工作，那就都用了。你给它一个明确的子集（“`-fno-exceptions`，禁 `shared_ptr` 暴露，禁 `operator` 重载，只允许 `static_cast`，`std::vector`/`std::string` 之外的 STL 先问”），它的 C++ 质量能直接提升两个等级。

这和 Rust 的情况也一样：Rust 之所以“天然好看”，是因为**它的有效子集恰好等于它的全语言**。你不需要写规范，编译器替你做了。

---
## 🧑‍💻 User

可以理解成，某种意义上，每个组织都在讲自己的方言？
我现在认真在研究rust的二级语言
设计一个高级语言 编译目标是rust
你有什么好的idea吗

---
## 😀 默认助手 (7)

# 一、方言：可以，但需要再准确一点

你说得对，但 **C++ 的“方言”差异不止在风格，更在语义层面**。

- 风格上的方言：命名、缩进、`m_` 前缀等差异，不影响作者想表达什么。
- **语义层面**的方言：`class Foo` 在不同组织里含义完全不同。它可能表示“抛异常且可继承”，也可能表示“`-fno-exceptions`、没有虚函数、只能通过 `Foo*` 使用”，还可能表示“值类型、只能拷贝、禁止移动”。这些差异是**同一个词对应两门不同的语言**。

所以你读别家 C++ 时，真正费劲的地方在于**要先搞清对方的语义约定**，风格倒还在其次。

Rust 目前只有风格层面和 API 生态层面的方言（`anyhow`/`thiserror`、sync/async、`dyn`/泛型、`unsafe` 的用法），**核心语义没有变**。这是 Rust 比 C++ 更好的唯一关键原因。

由此得到你设计的第一条启示：**方言不可避免，所以要把它做成明确、可检查的显式产物。**

```
dialect.toml
  banned:  [ "macro_rules", "operator overload", "unsafe", "Rc<RefCell<..>>" ]
  required: [ "deny(unused_must_use)", "clippy::pedantic" ]
  allowed_crates: [ "serde", "thiserror", "tracing" ]
```

编译器读取这个文件，并**同时**输出 `rustfmt.toml`、`clippy.toml` 和文件头部的 `#![deny(...)]`。规范必须由机器执行。这也是上一轮那件 LLM 事件的解法：把 `dialect.toml` 交给模型即可。

---

# 二、先说定位：三个档位，别混

| 档 | 做什么 | 价值 | 难度 |
|---|---|---|---|
| **L1 语法层** | 保留 Rust 全部语义，只换语法 | 低（Rust 的难点不在语法） | 极低 |
| **L2 语义层** | 增加 Rust 没有的东西，并降级到 Rust | **高** | 中 |
| **L3 所有权层** | 换掉 borrow checker 的用法 | **最高** | 高 |

**不要做 L1。** 大家讨厌 Rust 的原因在于所有权、`async`、错误处理，语法倒还在其次；换语法解决不了任何实际问题。

**要做的组合是：L3 的调用约定 + L2 的效果系统。** 这两件事有一个共同的非常好的性质：

> **它们都只存在于函数签名里。**

调用约定决定参数是借还是拿走；效果决定函数会不会 `await`、会不会失败、会不会分配。这两件事都不需要重写函数体，只需要**改签名和调用点的标记**。降级是机械的。而且它们恰好是 Rust 里体感最痛的两个地方。

这就是我建议的项目主线：**做“签名层”的语言，不做“表达式层”的语言。**

---

# 三、三条铁律（决定生死）

**P1. 输出的 Rust 必须是人能读的。**
如果生成的 Rust 满足不了这一点，你的语言就只是一台黑箱编译器。Rust 必须是目标语言，不能只当中间表示（IR）。要求是：`rustfmt` 过、可 commit、可 diff、可手改。

**P2. 你的语言必须比 Rust 更受限，不能更自由。**
这是最容易失败的一条。同一轮提到的所有失败案例都死在这里。如果某种语义 Rust 表达不了，你的语言也不能有；否则你的降级就成了“靠运行时库模拟”，那时你实际在写 VM。

**P3. 一个特性，只有一种降级（单降级原则）。**
这条很反直觉，但很重要。C++ 的“一万种方法”是因为每个特性都有 N 种实现策略。如果 `maybe` 有时降成 `Options`，有时降成 `(bool, T)`，你就把 C++ 的病复制到了编译器里。

**唯一的降级方式，应该写在文档里，每特性一页，精确到生成的 Rust 长什么样。那份文档就是你的 spec。**

顺带一个推论：**源码语言里不要有引用类型。** 一旦 `&T` 出现在类型位置，生命周期就会渗透进来。表面类型就是纯值类型，`&`/`&mut`/`Box`/`Arc` **全部由编译器决定**。

---

# 四、我推荐的 idea（按价值排序）

## ★★★ ① 参数约定四关键词（用 Hylo 那一套）

这是 borrow checker 的“不使用生命周期标注”的答案，而且已经被验证过。只有四个词：

| 关键字 | 含义 | 降成 |
|---|---|---|
| `let`（默认） | 只读 | `&T` |
| `inout` | 可原地改（调用点写 `&x`） | `&mut T` |
| `sink` | 拿走所有权 | `T` |
| `set` | 未初始化时传入，去初始化它 | `&mut T` + 保证只写一次 |

```
fn push_sorted(xs: inout List<Int>, x: Int)
```
```rust
pub fn push_sorted(xs: &mut Vec<i64>, x: i64)
```

调用点 `&v` 标记可变，和 Swift 的 `inout` 一样。**整个语言不需要出现一个 `'a`。**

> 关键决定：**结构体里不许存引用。** Rust 生命周期复杂度 80% 来自“远距离引用”（结构体里持有 `&T`）。把这条禁掉，所有借用的生命周期都变成**局部**的，函数级推断就够了。需要长期引用怎么办？明确说 `ref`（降成 `Rc`），并让编译器在它太慢的地方给一条 warning。
>
> **这是全篇我认为最值钱的一条。** 它本身就是一整套语言设计。
>
> 可参考的开源项目：Hylo（原 Val）就是干这个的——`let`/`inout`/`sink`/`set`、`&` 标记 mutation、`is Movable` / `is Deinitializable`（编译期检查你是否真的消费掉了）、“编译器推断借用”。它用 Swift 写、走 LLVM，**没有降级到 Rust**。这就是空位。

注意：**借它的约定，不要借它的 subscript / `yield` 投影。** Rust 没有表达式级 `yield`（generators 不稳定），那块你降不下去。

## ★★★ ② 效果（effect）：一把抓住 async + 错误 + 分配 + unsafe + 纯

Rust 把东西分散在五个地方：`async`（签名）、`Result`（返回值）、`?`（表达式）、panic（隐性）、alloc（隐性）。语言把它收成一个轴：

```
fn fetch(u: Url) -> User / net, fall
fn parse(s: Str) -> Config / fail
fn render(c: Config) -> Str            // 纯的，只有这一种能不标注
```

降级规则是纯机械的：

```rust
pub async fn fetch(u: &Url) -> Result<User, Fetch<'a>> { ... }
pub fn parse(s: &str) -> Result<Config, ParseError> { ... }
fn render(c: &Config) -> String { ... }
```

**最好的一点：同一个函数，可以按调用方的颜色生成两份。**

```
fn load(x: Int) -> User / net          // 一个源，一份声明

// 调用方是 async → 生成 async fn，用 .await
// 调用方是 sync  → 生成阻塞版
```

Koka 的 effect polymorphism 是这思路的正统出处。Rust 的 `async` 染色是社区公认第一大痛点；而 Hylo 把“no function coloring”列成明确目标。**这个方向没人给 Rust 做过，而且它天然适合“降级”**：你只是在算每个调用点需要什么、生成哪个形状的签名，不用动类型系统。

风险也要说清：Rust 的 `async` 还拖着 `Send` bound、`async fn` in trait（刚稳定）、future 的生命周期捕获（`use<..>`）。**你的效果系统要和这些一一对应，别造出 Rust 表达不了的形状。**

## ★★★ ③ 词法 arena：有 GC 的写法，没有 GC 的代价

真正让人想放弃 Rust 的，往往是“**每个类型都要现在就想清所有权**”，borrow checker 本身倒未必如此。arena 让你能“先写、后优化”：

```
arena {
    let tmp = Thing::new()          // 块内随便分配、随便互相引用
    tmp.child.parent = tmp          // 环？随便
}                                    // 块结束，全部释放
```

```rust
let bump = bumpalo::Bump::new();
let tmp: &Thing = bump.alloc(Thing::new());
// &'bump Thing，环都能写
```

**语法上像脚本语言，语义上是 `bumpalo`。** 零成本 GC。这是目前最被低估的设计空间：它给了你“GC 语言的自由”，但你付出的不是 runtime，而是**一个块作用域**。

## ★★★ ④ 图/环/共享：别让用户碰 `Rc<RefCell<>>`

Rust 的真正难点在于链表、图、GUI 树和父子指针，学不会 borrowck 还在其次。语言必须给出唯一答案：**“共享可变节点”就是 arena + 代际索引（slotmap）**。

```
node Tree { children: List<ref Tree> }     // 表面写着引用
```
```rust
pub struct Tree { children: Vec<NodeId> }   // 降级成 Vec + u32
pub struct NodeId(u32);                     // 加代际验证，删了会 panic 而不是悬垂
```

**这是让“普通 OOP 程序员”能写出 Rust 的唯一途径。** 也让 P2 成立（比 Rust 更受限：只有一种共享方式）。

## ★★ ⑤ 统一错误模型，顺便干掉 `anyhow`/`thiserror` 分裂

```
fn load(p: Path) -> Config / io, parse        // 错误集写出来，但不用自己造 enum
```

降级：每个函数在边界生成一个 `enum LoadError { Io(io::Error), Parse(ParseError) }` + `impl From` + `?`。调用方想合成更大的集合就自动生成更大的 enum。

**现在 Rust 里的 `anyhow` vs `thiserror` vs `Box<dyn Error>` vs `(errno)` 就是你自己在本轮问的“方言分裂”，只不过发生在语义层。** 语言层一次统一掉。

## ★★ ⑥ 算术语义不许随 build profile 变

**这是 Rust 违背自己原则的地方**：`+` 在 debug 里 panic、在 release 里 wrap，而且是可开关的。同一段源码两种语义，比 C++ 还糟。语言强制：

```
a + b      → checked_add().expect()   // 或纳入 fail 效果
a +% b     → wrapping_add()
a +| b     → saturating_add()
```

一个操作符三个语义，但每个都是**显式的**。

## ★★ ⑦ `Str` 只有一种

Rust 有两个字符串类型，加上 `String`/`&str`/`Box<str>`/`Cow<str>` 就是五个。你的语言只有 `Str`，**由位置决定降级**：参数位 → `&str`，字段位 → `String`，返回值 → `String`。同理 `List<T>` 参数位 → `&[T]`、返回 → `Vec<T>`。

**“只有一个字符串类型”是 Rust 相比 Go 的最大磨擦点之一**，你可以直接删掉它。

## ★ ⑧ 模块：文件即模块

没有 `mod.rs`、没有 `super::super::`、没有 `pub use` 手工转出。文件名就是模块路径，编译器自动生成 `mod` 树和规范的 `use`。Gleam 和 OCaml 的做法可以借鉴。

## ★ ⑨ 不隐藏分配

效果里加一个 `alloc`。写了 `alloc` 的函数能叫任何函数；纯函数叫不了 `alloc` 的。**你的 `format!` / `Vec::push` / `Box::new` 会变成编译错误。** 对嵌入式/实时用户而言，这个卖点本身就能支撑一个产品。

<details>
<summary><b>⑩ dialect.toml 与 <code>--explain</code>（元层面，但必做）</b></summary>

- `dialect.toml` 上文说过了。它是“规范必须机器执行”的落地。
- **必须有一个 `--explain` 模式**：对任意一行打印“我推断你是 `&mut`、我推断你 `alloc` 了、我推断这个 `Str` 需要堆上”。**所有推断出来的东西，都必须能在某个模式里打印出来**，否则用户永远学不会你的心智模型（也就是 Rust 用户抱怨 borrow checker 的根源）。
- **诊断映射**：`cargo --message-format=json` 给了 span，你维护一张 source map 把它映回你的语言。这不是可选项，因为最终报告的是 rustc 的错误。
- **确定性降级**：同输入、同输出，逐字节。这样生成的 `.rs` 能 commit、能 diff。**“可复现”是能交给别人 review 的前提。**

</details>

---

# 五、明确不要做的事

| 别做 | 为什么 |
|---|---|
| “比 Rust 更自由的语言” | 降级一定失败；这是 L3 项目最容易死的方式 |
| 自建 runtime / GC / VM | 那你就不是“目标为 Rust”了，那是 Rust 写的虚拟机 |
| 动态类型 / 反射 | 降级会变成 `HashMap<String, Value>` 地狱（Grift 就是这种方式失败的） |
| 自己的 stdlib | crates.io 是你最大的优势，别重造 |
| 隐式生成 `unsafe` | 你的“安全”声明会变成空话（c2rust 的教训） |
| 表达式级黑魔法（`yield` 投影、代数效应 handler） | Rust 表达式层没有对应物，降不下去 |
| 让泛型全面展开 | 单态化 + 高档泛型 = 编译时间灾难。**限制泛型形状，或让热路径降成 `dyn`** |

---

# 六、前人尸体，以及能借鉴的东西

<details>
<summary>“编译到 Rust”这片地基本是空的，原因很有信息量</summary>

- **Grift**：编译到 Rust 的（偏动态）语言。失败原因：动态 + `Rc<RefCell<>>` 满地走 + 处处 `HashMap<String, Value>`。**教训 = 铁律 P2。**
- **Ruchy**：自称“systems-oriented scripting language, transpiles to Rust”。定位自相矛盾，一人项目。
- **c2rust**：能出 Rust，但输出 `unsafe` 占满屏 → 安全目标没达成。
- **DARPA TRACTOR**：`Translating All C to Rust`，官方项目，目标“达到高手的代码风格水平”。注意它的存在本身说明一件事：**“输出得像人写的 Rust”是一个公开承认的难题，而且是 DARPA 级难题。**
- **Verus / Prusti / Creusot / Hax（F\*→Rust）**：证明侧的“front-end 输出 Rust”，展示了“签名 + 注解 → Rust”这条路能走通。
- **Hylo（原 Val）**：最接近你的目标。**mutable value semantics + 编译器推断借用、零生命周期标注 + 四个参数约定 + `is Deinitializable` 的消费检查 + 泛型不单态化（存在化，跑时传类型）。** 但它走 LLVM，不碰 Rust，生态为零。**“Hylo 的手感 + Rust 的生态”就是空位。**
- **TypeScript 的教训**：TS 赢是因为它**不替换 JS**，只在上面加东西，而且把 interop 做成一等公民。所以：**你的语言必须能任意调用 crates.io，而且现有 Rust 能反过来调你。** 这比语言设计本身更重要。

</details>

**interop 的具体做法**（这条比语言设计本身更能决定成败）：`extern rust` 声明块 + `rust! { ... }` 内联转义 + 一个**从 `rustdoc` JSON 自动生成绑定**的工具（`rustdoc-types` crate 能拿到一个 crate 的完整公开 API）。这意味你不需要手工维护绑定层。

---

# 七、MVP 路线

1. **阶段 0（几周，但最赚）**：先写一个 **“Rust → Rust” 的 pretty-printer + dialect 检查器**。它强迫你把“我要避开 Rust 的哪些特性”写成可执行的东西。顺带这个工具它自己就有人要。
2. **阶段 1**：函数 + 结构体 + `match` + 四个参数约定 + 错误效果。**大约 3000 行。** 目标：能写一个 CLI 工具，生成能编译、并经过 `rustfmt` 的 Rust。
3. **阶段 2**：`async` 效果 + 双色生成。
4. **阶段 3**：arena 块 + `NodeId` 图。
5. **阶段 4**：interop（rustdoc JSON 自动绑定）。

**衡量指标（客观，不用考虑“好不好用”）**：

- 生成的 Rust 能不能被一个 Rust 程序员直接读懂、直接改？让他读一段，不要给他看源代码语言。
- **源码行数 / 生成行数**。如果比值接近 1，说明你只是在换语法（L1），那就没有价值。目标应该是 1:2 到 1:3 之间，**并且生成的那 3 倍代码全部直接易懂，没有任何隐藏的运行时机制**。
- 有没有出现没有解释的 `unsafe`、`clone` 和 `Box<dyn ...>`。

---

# 最后一句

你现在的直觉其实是对的：**C++ 的解法是每个组织定义一门子集语言；Rust 的解法是编译器替所有组织定义好**。你要做的第三件事——**为 Rust 造一个“子集语言”，但把子集的定义权和降级规则一起交出去**——恰好是这个空间里唯一没被占的位置。

真正要小心的只有一件事：**别在追求“更自由”的时候把降级做穿了**。你的语言的卖点，必须是“我限制了你自己，换来了可预测的 Rust”；“Rust 很烦，我给你省掉点烦”并不够。
